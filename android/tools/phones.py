"""Build deterministic accent-specific pronunciations, in Kokoro's own alphabet."""
import csv
import hashlib
import io
import json
from pathlib import Path
import re
import sys
import urllib.request
import zipfile

HERE = Path(__file__).resolve().parent
LEXICON = json.loads((HERE/'lexicon.json').read_text(encoding='utf-8'))
# Resolve homographs from the textbook sense rather than the often multi-part POS tag.
SENSE = {
    'attribute':'VERB','complement':'VERB','confines':'NOUN','console':'VERB',
    'elaborate':'ADJ','imprint':'NOUN','insult':'VERB','interchange':'NOUN',
    'rebel':'VERB'
}
def prepare(root):
    if all((root / (loc+'_'+kind+'.json')).exists() for loc in ('us','gb') for kind in ('gold','silver')):
        return
    with urllib.request.urlopen("https://pypi.org/pypi/misaki/0.9.4/json",timeout=40) as r:
        meta=json.load(r)
    file=next(i for i in meta['urls'] if i['filename'].endswith('.whl'))
    with urllib.request.urlopen(file['url'],timeout=60) as r:
        raw=r.read()
    assert hashlib.sha256(raw).hexdigest()==file['digests']['sha256']
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        for name in z.namelist():
            if re.fullmatch('misaki/data/(us|gb)_(gold|silver).json',name):
                (root/Path(name).name).write_bytes(z.read(name))

def phonemes(root,language):
    lex = {}
    for kind in ('silver','gold'):
        d=json.loads((root/(language+'_'+kind+'.json')).read_text(encoding='utf8'))
        for k,v in d.items():
            lex.setdefault(k.lower(),v)
        lex.update(d)
    for line in (HERE/'phonetics.tsv').read_text(encoding='utf-8').splitlines():
        if not line or line.startswith('#'):continue
        key,us,gb=line.split('\t')
        if (value:=us if language=='us' else gb)!='-':
            lex[key]=value
    def pronounce(text):
        words=text.lower().split()
        parts=[]
        for i,t in enumerate(words):
            v=lex[t]
            if isinstance(v,dict):
                v=v[SENSE.get(t,'DEFAULT')]
            if len(words)>1 and i<len(words)-1:
                if t in ('a','an','and','of','to','for','the'):
                    nextword=words[i+1]
                    vowel=nextword.startswith(('a','e','i','o','u')) and not nextword.startswith(('uni','usua'))
                    v={'a':'ə','an':'ən','of':'əv','for':('fəɹ' if language=='us' or vowel else 'fə'),
                       'to': ('tu' if vowel else 'tə'),'and':'ənd','the': ('ði' if vowel else 'ðə')}[t]
            parts.append(v)
        return ' '.join(parts)
    return {key:pronounce(read) for key,read,*_ in LEXICON}

if __name__=='__main__':
    root=Path(sys.argv[1])
    prepare(root)
    a,b=[phonemes(root,k) for k in ('us','gb')]
    vocab=json.loads((root/'tokenizer.json').read_text(encoding='utf8'))['model']['vocab']
    for k in a:
        bad=set(a[k]+b[k])-set(vocab)
        if bad:raise ValueError((k,bad))
    with (HERE/'pronunciations.tsv').open('w',newline='',encoding='utf-8') as f:
        out=csv.writer(f,delimiter='\t',lineterminator='\n')
        out.writerow(['wordKey','spoken','en-US','en-GB'])
        for k,v,*_ in LEXICON:out.writerow([k,v,a[k],b[k]])
    print(len(a),'accent pairs')
