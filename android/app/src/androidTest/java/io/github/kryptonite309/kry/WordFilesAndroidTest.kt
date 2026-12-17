package io.github.kryptonite309.kry

import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.io.ByteArrayOutputStream
import java.nio.charset.Charset
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** Exercises Android's bundled pull parser and character sets independently of the host JVM. */
@RunWith(AndroidJUnit4::class)
class WordFilesAndroidTest {
    @Test fun importAndExportWithPlatformCodecs() {
        val original = "词条,中文,词性,例句\nlight,光线,n.,Turn on the [[light]]."
        val source = original.byteInputStream(Charset.forName("GB18030"))
        val imported = WordFiles.convert(WordFiles.read(source, "旧词库.csv"))
        val word = imported.rows.single()
        assertEquals(ImportRow("light", "光线", "n.", "Turn on the [[light]]."), word)
        val out = ByteArrayOutputStream()
        WordFiles.csv(sequenceOf(listOf("word", "meaning", "pos", "example"),
            listOf(word.term, word.meaning, word.pos, word.examples)), out)
        val roundTrip = WordFiles.convert(WordFiles.read(out.toByteArray().inputStream(), "导出.csv"))
        assertEquals(imported.rows, roundTrip.rows)
    }

    @Test fun parseWorksheetWithAndroidXmlPullParser() {
        val out = ByteArrayOutputStream()
        val ns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
        ZipOutputStream(out).use { zip ->
            fun part(name: String, xml: String) {
                zip.putNextEntry(ZipEntry("xl/$name"))
                zip.write(xml.toByteArray())
                zip.closeEntry()
            }
            part("workbook.xml", """<workbook xmlns:r="$ns"><sheets><sheet r:id="rId1"/></sheets></workbook>""")
            part("_rels/workbook.xml.rels", """<Relationships>
                <Relationship Id="rId1" Type="$ns/worksheet" Target="worksheets/words.xml"/>
                </Relationships>""")
            part("sharedStrings.xml", "<sst><si><t>rain</t></si></sst>")
            part("worksheets/words.xml", """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                    <sheetData>
                        <row r="1"><c r="A1" t="s"><v>0</v></c>
                            <c r="B1" t="inlineStr"><is><t>雨 &amp; 下雨</t></is></c></row>
                        <row r="2"><c r="A2" t="str"><v>skip</v></c>
                            <c r="B2"><f>1+1</f><v>2</v></c></row>
                    </sheetData>
                </worksheet>""".trimIndent())
        }
        val result = WordFiles.convert(WordFiles.read(out.toByteArray().inputStream(), "词表.xlsx"))
        assertEquals(listOf(ImportRow("rain", "雨 & 下雨", "", "")), result.rows)
        assertEquals(1, result.skipped)
        assertTrue(result.warnings.any { "公式" in it })
    }
}
