"""Render local Kokoro v1.0 audio once on a build machine. APK playback is model-free."""
import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import csv
import hashlib
import io
import json
from pathlib import Path
import subprocess
import time

import imageio_ffmpeg
import numpy as np
import onnxruntime as ort
import soundfile as sf

from fetch_voice import FILES

HERE=Path(__file__).resolve().parent
ASSETS=HERE.parent/'app'/'src'/'main'/'assets'
ACCENTS=(('us','af_heart'),('gb','bf_emma'))
RATE=24000

def fingerprint(path):
    with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()

def normalize(wave):
    samples=wave.reshape(-1).astype('float32')
    if not np.isfinite(samples).all() or len(samples)<2000:raise ValueError('invalid samples')
    voiced=np.flatnonzero(np.abs(samples)>.003)
    if len(voiced)<120:raise ValueError('silent')
    cut=samples[max(0,voiced[0]-480):voiced[-1]+1921].copy()
    # Keep quiet initial consonants. Only trim the regions outside the speech envelope.
    edge=min(96,len(cut)//2)
    cut[:edge]*=np.linspace(0,1,edge)
    cut[-edge:]*=np.linspace(1,0,edge)
    active=cut[np.abs(cut)>.003]
    gain=min(.88/max(np.abs(cut)),.108/np.sqrt(np.mean(active**2)))
    return np.pad(cut*gain,(300,840)).astype('<f4')

def compress(samples):
    cmd=[ffmpeg,'-hide_banner','-loglevel','error','-f','f32le','-ar',str(RATE),'-ac','1',
         '-i','pipe:0','-map_metadata','-1','-ac','1','-codec:a','libopus','-b:a','32k',
         '-vbr','constrained','-application','voip','-frame_duration','20','-bitexact','-f','ogg','pipe:1']
    return subprocess.run(cmd,input=samples.tobytes(),check=True,stdout=subprocess.PIPE,
                          creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0)).stdout

def analyze(ogg):
    a,hz=sf.read(io.BytesIO(ogg),dtype='float32')
    length=len(a)/hz
    if a.ndim!=1 or not .18<=length<=7 or not np.isfinite(a).all():raise ValueError('length or channels')
    level=float(np.sqrt(np.mean(a**2)))
    peak=float(np.max(np.abs(a)))
    if not .012<=level<.22 or peak>1.02:raise ValueError(('level',level,peak))
    return round(length,4),round(level,4),round(peak,4)

def job(row):
    i,key,loc,voice,phones=row
    name=hashlib.sha256((voice+'|'+phones+'|v2-us-stop-gb-plain-speed-0.97').encode('utf8')).hexdigest()
    dest=cache/(name+'.ogg')
    if not dest.is_file() and not args.pack_only:
        ids=[vocab[t] for t in (phones+('.' if loc=='us' else ''))]
        inputs={'input_ids':np.array([[0,*ids,0]],np.int64),'style':styles[voice][min(len(ids),509)].reshape(1,-1),
                'speed':np.asarray([.97],np.float32)}
        pcm=session.run(['waveform'],inputs)[0]
        stream=compress(normalize(pcm))
        analyze(stream)
        tmp=cache/(name+'.'+str(i)+'.part')
        tmp.write_bytes(stream)
        tmp.replace(dest)
    sample=dest.read_bytes()
    return [key,loc,dest.name,*analyze(sample),hashlib.sha256(sample).hexdigest()]

def pack(results):
    index={}
    with (cache/'voices.kry').open('wb') as dest:
        for key,loc,filename,*_ in results:
            data=(cache/filename).read_bytes()
            index.setdefault(key,[]).extend([dest.tell(),len(data)])
            dest.write(data)
    assert len(index)==len(words) and all(len(v)==4 for v in index.values())
    audio=(cache/'voices.kry').read_bytes()
    assert len(audio)<24400000
    (ASSETS/'voices.kry').write_bytes(audio)
    (ASSETS/'voice-index.json').write_text(json.dumps(index,ensure_ascii=False,separators=(',',':'))+'\n',encoding='utf-8',newline='\n')
    print('bundle bytes',len(audio),'SHA256',hashlib.sha256(audio).hexdigest())

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('root',type=Path)
    parser.add_argument('--sample',nargs='+')
    parser.add_argument('--jobs',default=3,type=int)
    parser.add_argument('--pack-only',action='store_true')
    args=parser.parse_args()
    cache=args.root/'rendered'
    cache.mkdir(parents=True,exist_ok=True)
    for path,sha in FILES.items():
        assert fingerprint(args.root/Path(path).name)==sha,path
    with (HERE/'pronunciations.tsv').open(encoding='utf-8') as f:
        words=list(csv.reader(f,delimiter='\t'))[1:]
    if not args.pack_only:
        ffmpeg=imageio_ffmpeg.get_ffmpeg_exe()
        vocab=json.loads((args.root/'tokenizer.json').read_text(encoding='utf-8'))['model']['vocab']
        styles={v:np.fromfile(args.root/(v+'.bin'),np.float32).reshape(-1,256) for _,v in ACCENTS}
        conf=ort.SessionOptions()
        conf.intra_op_num_threads=3
        conf.inter_op_num_threads=1
        conf.add_session_config_entry('session.intra_op.allow_spinning','0')
        session=ort.InferenceSession(str(args.root/'model.onnx'),sess_options=conf,providers=['CPUExecutionProvider'])
    rows=[(2*i+n,w[0],loc,voice,w[2+n]) for i,w in enumerate(words)
          if not args.sample or w[0] in args.sample for n,(loc,voice) in enumerate(ACCENTS)]
    results={}
    errors=[]
    start=time.monotonic()
    with ThreadPoolExecutor(args.jobs) as pool:
        futures={pool.submit(job,r):r for r in rows}
        for future in as_completed(futures):
            row=futures[future]
            try:
                results[row[0]]=future.result()
            except Exception as exc:
                errors.append([row,repr(exc)])
                print('ERROR',row,exc,flush=True)
            if len(results)%100==0:print(len(results),'/',len(rows),round(time.monotonic()-start,1),'s',flush=True)
    ordered=[results[k] for k in sorted(results)]
    name='sample' if args.sample else 'report'
    (args.root/(name+'.json')).write_text(json.dumps(ordered,ensure_ascii=False,indent=1),encoding='utf-8')
    if errors:raise RuntimeError(str(errors[:8]))
    if args.sample:
        clips=[]
        for row in ordered:
            print(row[:2],row[3:6])
            a,hz=sf.read(cache/row[2])
            clips.extend([a,np.zeros(int(hz*.28))])
        sf.write(args.root/'sample.wav',np.concatenate(clips),hz)
    else:pack(ordered)
