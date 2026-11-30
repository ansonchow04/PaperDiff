"""Generate deterministic DOCX fixtures for PaperDiff tests.

Run with the bundled Python:
    python tests/generate_test_data.py
No network access is required. The script intentionally writes only under tests/TestData.
"""

from __future__ import annotations

import os
import shutil
import zipfile
from pathlib import Path
from xml.sax.saxutils import escape

from PIL import Image, ImageDraw
from docx import Document
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK
from docx.oxml import OxmlElement, parse_xml
from docx.oxml.ns import qn
from docx.shared import Inches, Pt, RGBColor
from lxml import etree

ROOT = Path(__file__).resolve().parent
DATA = ROOT / "TestData"
ASSETS = ROOT / "TestAssets"
W_NS = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
R_NS = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
PKG_REL_NS = "http://schemas.openxmlformats.org/package/2006/relationships"
CT_NS = "http://schemas.openxmlformats.org/package/2006/content-types"


def reset() -> None:
    if DATA.exists():
        shutil.rmtree(DATA)
    DATA.mkdir(parents=True)
    ASSETS.mkdir(parents=True, exist_ok=True)


def make_images() -> tuple[Path, Path]:
    old = ASSETS / "figure_old.png"
    new = ASSETS / "figure_new.png"
    img = Image.new("RGB", (640, 360), "white")
    d = ImageDraw.Draw(img)
    d.rectangle((20, 20, 620, 340), outline=(37, 99, 235), width=6)
    d.ellipse((120, 80, 340, 280), fill=(96, 165, 250))
    d.text((370, 140), "OLD RESULT", fill=(30, 41, 59))
    img.save(old)
    img = Image.new("RGB", (640, 360), "white")
    d = ImageDraw.Draw(img)
    d.rectangle((20, 20, 620, 340), outline=(15, 123, 63), width=6)
    d.polygon([(150, 240), (300, 70), (450, 240)], fill=(74, 222, 128))
    d.text((370, 140), "NEW RESULT", fill=(30, 41, 59))
    img.save(new)
    return old, new


def set_run(run, *, bold=None, italic=None, size=None, font=None, color=None,
            superscript=None, subscript=None):
    if bold is not None:
        run.font.bold = bold
    if italic is not None:
        run.font.italic = italic
    if size is not None:
        run.font.size = Pt(size)
    if font is not None:
        run.font.name = font
    if color is not None:
        run.font.color.rgb = RGBColor(*color)
    if superscript is not None:
        run.font.superscript = superscript
    if subscript is not None:
        run.font.subscript = subscript


def add_complex_field(paragraph, instruction: str, result: str) -> None:
    begin = paragraph.add_run()
    fld = OxmlElement("w:fldChar")
    fld.set(qn("w:fldCharType"), "begin")
    begin._r.append(fld)

    instruction_run = paragraph.add_run()
    instr = OxmlElement("w:instrText")
    instr.set(qn("xml:space"), "preserve")
    instr.text = " " + instruction + " "
    instruction_run._r.append(instr)

    separate = paragraph.add_run()
    fld = OxmlElement("w:fldChar")
    fld.set(qn("w:fldCharType"), "separate")
    separate._r.append(fld)

    paragraph.add_run(result)

    end = paragraph.add_run()
    fld = OxmlElement("w:fldChar")
    fld.set(qn("w:fldCharType"), "end")
    end._r.append(fld)


def add_omml_equation(paragraph, numerator: str, denominator: str, prefix: str = "Equation: ") -> None:
    if prefix:
        paragraph.add_run(prefix)
    xml = f"""
    <m:oMathPara xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math"
                 xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
      <m:oMath>
        <m:f>
          <m:num><m:r><m:t>{escape(numerator)}</m:t></m:r></m:num>
          <m:den><m:r><m:t>{escape(denominator)}</m:t></m:r></m:den>
        </m:f>
      </m:oMath>
    </m:oMathPara>
    """
    paragraph._p.append(parse_xml(xml))


def add_table(doc, rows: list[list[str]], style: str = "Table Grid") -> None:
    table = doc.add_table(rows=len(rows), cols=len(rows[0]))
    try:
        table.style = style
    except Exception:
        pass
    for r, row in enumerate(rows):
        for c, value in enumerate(row):
            table.cell(r, c).text = value


def add_heading(doc, text: str, level: int):
    p = doc.add_heading(text, level=level)
    return p


def add_page_break_paragraph(doc) -> None:
    p = doc.add_paragraph()
    p.add_run().add_break(WD_BREAK.PAGE)


def base_document(title: str) -> Document:
    doc = Document()
    normal = doc.styles["Normal"]
    normal.font.name = "Calibri"
    normal.font.size = Pt(10.5)
    section = doc.sections[0]
    section.top_margin = Inches(0.75)
    section.bottom_margin = Inches(0.75)
    section.left_margin = Inches(0.9)
    section.right_margin = Inches(0.9)
    header = section.header.paragraphs[0]
    header.text = "PaperDiff test manuscript — confidential draft"
    header.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    return doc


def patch_docx(path: Path, *, footnotes: list[str] | None = None,
               comments: list[str] | None = None, tracked_xml: str | None = None) -> None:
    with zipfile.ZipFile(path, "r") as zin:
        entries = {name: zin.read(name) for name in zin.namelist()}

    document = entries["word/document.xml"].decode("utf-8")
    rels = entries["word/_rels/document.xml.rels"].decode("utf-8")
    content_types = entries["[Content_Types].xml"].decode("utf-8")

    if footnotes:
        for idx, note in enumerate(footnotes, start=1):
            placeholder = f"[[FN{idx}]]"
            marker = f'<w:footnoteReference w:id="{idx}"/>'
            if placeholder in document:
                import re
                pattern = re.compile(
                    r"<w:r[^>]*>\s*<w:t[^>]*>" + re.escape(placeholder) +
                    r"</w:t>\s*</w:r>", re.S)
                replacement = (
                    '<w:r><w:rPr><w:vertAlign w:val="superscript"/></w:rPr>'
                    + marker + "</w:r>"
                )
                document = pattern.sub(replacement, document, count=1)
            else:
                document = document.replace("</w:body>", marker + "</w:body>", 1)

        notes = [note for note in footnotes]
        note_xml = ['<?xml version="1.0" encoding="UTF-8" standalone="yes"?>',
                    f'<w:footnotes xmlns:w="{W_NS}">',
                    '<w:footnote w:type="separator" w:id="-1"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>',
                    '<w:footnote w:type="continuationSeparator" w:id="0"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>']
        for idx, note in enumerate(notes, start=1):
            note_xml.append(
                f'<w:footnote w:id="{idx}"><w:p><w:pPr><w:pStyle w:val="FootnoteText"/></w:pPr>'
                f'<w:r><w:rPr><w:vertAlign w:val="superscript"/></w:rPr><w:footnoteRef/></w:r>'
                f'<w:r><w:t xml:space="preserve"> {escape(note)}</w:t></w:r></w:p></w:footnote>')
        note_xml.append("</w:footnotes>")
        entries["word/footnotes.xml"] = "".join(note_xml).encode("utf-8")
        rels = rels.replace(
            "</Relationships>",
            f'<Relationship Id="rIdPaperDiffFootnotes" Type="{R_NS}/footnotes" Target="footnotes.xml"/></Relationships>')
        content_types = content_types.replace(
            "</Types>",
            '<Override PartName="/word/footnotes.xml" '
            'ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml"/></Types>')

    if comments:
        for idx, _ in enumerate(comments):
            placeholder = f"[[CM{idx}]]"
            if placeholder in document:
                replacement = (
                    f'<w:commentRangeStart w:id="{idx}"/>'
                    '<w:r><w:t xml:space="preserve">[commented text]</w:t></w:r>'
                    f'<w:commentRangeEnd w:id="{idx}"/>'
                    f'<w:r><w:commentReference w:id="{idx}"/></w:r>'
                )
                import re
                pattern = re.compile(
                    r"<w:r[^>]*>\s*<w:t[^>]*>" + re.escape(placeholder) +
                    r"</w:t>\s*</w:r>", re.S)
                document = pattern.sub(replacement, document, count=1)
        comment_xml = ['<?xml version="1.0" encoding="UTF-8" standalone="yes"?>',
                       f'<w:comments xmlns:w="{W_NS}">']
        for idx, comment in enumerate(comments):
            comment_xml.append(
                f'<w:comment w:id="{idx}" w:author="Reviewer" w:initials="R" '
                f'w:date="2024-01-02T00:00:00Z"><w:p><w:r><w:t xml:space="preserve">'
                f'{escape(comment)}</w:t></w:r></w:p></w:comment>')
        comment_xml.append("</w:comments>")
        entries["word/comments.xml"] = "".join(comment_xml).encode("utf-8")
        rels = rels.replace(
            "</Relationships>",
            f'<Relationship Id="rIdPaperDiffComments" Type="{R_NS}/comments" Target="comments.xml"/></Relationships>')
        content_types = content_types.replace(
            "</Types>",
            '<Override PartName="/word/comments.xml" '
            'ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml"/></Types>')

    if tracked_xml:
        # w:sectPr must remain the last block-level child of w:body.
        sect_index = document.rfind("<w:sectPr")
        if sect_index > 0:
            document = document[:sect_index] + tracked_xml + document[sect_index:]
        else:
            document = document.replace("</w:body>", tracked_xml + "</w:body>", 1)

    entries["word/document.xml"] = document.encode("utf-8")
    entries["word/_rels/document.xml.rels"] = rels.encode("utf-8")
    entries["[Content_Types].xml"] = content_types.encode("utf-8")

    temp = path.with_suffix(".tmp.docx")
    with zipfile.ZipFile(temp, "w", zipfile.ZIP_DEFLATED) as zout:
        for name, data in entries.items():
            zout.writestr(name, data)
    temp.replace(path)


def build_paper(path: Path, revised: bool, old_image: Path, new_image: Path) -> None:
    doc = base_document("Deep Learning for Scientific Document Analysis")
    title = doc.add_paragraph(style="Title")
    title.add_run("Deep Learning for Scientific Document Analysis")
    authors = doc.add_paragraph()
    authors.add_run("Alice Chen, Bob Smith, and Carol Wang").italic = True
    authors.add_run("\nSchool of Computer Science, Example University")

    add_heading(doc, "Abstract", 1)
    abstract = doc.add_paragraph()
    if not revised:
        abstract.add_run(
            "We present a robust method for analyzing scientific documents. "
            "Our approach is evaluated on 42 papers and improves accuracy by 3.5 percent. "
            "本文方法在真实论文数据集上取得了稳定提升，并保持较低的计算开销。")
    else:
        abstract.add_run(
            "We present a robust and practical method for analyzing scientific documents. "
            "Our approach is evaluated on 45 papers and improves accuracy by 4.8 percent. "
            "本文方法在真实论文数据集上取得了稳定且显著的提升，并保持较低的计算开销。")
    kw = doc.add_paragraph()
    kw.add_run("Keywords: ").bold = True
    kw.add_run("scientific documents; deep learning; layout analysis; 中英文混合")

    add_heading(doc, "1 Introduction", 1)
    p = doc.add_paragraph()
    p.add_run("Scientific document analysis is a challenging problem because papers interleave text, ")
    set_run(p.add_run("tables, figures, equations, citations"), bold=True)
    p.add_run(", and multilingual content. A reliable system must preserve the logical structure of the document while remaining efficient enough for interactive use. ")
    p.add_run("[[CM0]]")
    p.add_run("Prior work has explored rule-based pipelines and neural models, but robustness across publishers remains an open issue.")
    if revised:
        p.add_run(" In this revision, we clarify the scope of our contributions.")

    p = doc.add_paragraph()
    p.add_run("Related studies report strong results ")
    add_complex_field(
        p,
        'ADDIN ZOTERO_ITEM CSL_CITATION {"citationID":"CIT-001","citationItems":[{"id":"smith2020","itemData":{"id":"smith2020","type":"article-journal","title":"Document analysis at scale"}}],"properties":{"formattedCitation":"(Smith et al., 2020)"}}',
        "(Smith et al., 2020)")
    p.add_run(" on benchmark collections. As shown in ")
    add_complex_field(p, "REF _RefFigure1 \\h", "Figure 1")
    p.add_run(", performance varies considerably across document layouts.")

    add_heading(doc, "2 Methods", 1)
    add_heading(doc, "2.1 Dataset and preprocessing", 2)
    if revised:
        add_page_break_paragraph(doc)
    p = doc.add_paragraph()
    p.add_run("We use 42 papers from three publishers and normalize each page at 300 dpi. ")
    p.add_run("The baseline uses a threshold of 10")
    p.add_run("−3").font.superscript = True
    p.add_run(" and a learning rate of 5 × 10")
    p.add_run("−4").font.superscript = True
    p.add_run(". For chemical symbols we preserve H")
    p.add_run("2").font.subscript = True
    p.add_run("O and CO")
    p.add_run("2").font.subscript = True
    p.add_run(". The discussion of ")
    set_run(p.add_run("TP53"), italic=True)
    p.add_run(" follows the standard nomenclature. The concentration was 12 mg/kg in the control group. ")
    p.add_run("[[FN1]]")

    formula = doc.add_paragraph()
    if not revised:
        add_omml_equation(formula, "E", "mc^2", prefix="The energy relation is ")
    else:
        add_omml_equation(formula, "E", "mc^3", prefix="The revised energy relation is ")

    add_heading(doc, "3 Results", 1)
    p = doc.add_paragraph()
    p.add_run("Table 1 summarizes the main results. The proposed model improves F1 by 4.2 points over the strongest baseline, with a runtime of 1.8 seconds per page. ")
    p.add_run("These gains are consistent across the 42 test papers.")
    caption = doc.add_paragraph()
    caption.add_run("Table 1. Quantitative results on the internal benchmark.").bold = True
    add_table(doc, [
        ["Method", "F1", "Runtime (s/page)"],
        ["Baseline", "82.1", "2.4"],
        ["Ours", "86.3" if not revised else "88.9", "1.8" if not revised else "1.7"],
    ])

    p = doc.add_paragraph()
    p.add_run("Figure 1 illustrates the qualitative behavior of the model. ")
    p.add_run("[[CM1]]")
    p.add_run("The predicted layout remains stable under moderate noise and rotation.")
    image_para = doc.add_paragraph()
    image_para.alignment = WD_ALIGN_PARAGRAPH.CENTER
    image_para.add_run().add_picture(str(old_image if not revised else new_image), width=Inches(2.4))

    fig_caption = doc.add_paragraph()
    fig_caption.add_run("Figure 1. Qualitative comparison of layout predictions.").bold = True

    move_paragraph_text = (
        "Ablation experiments. The ablation study confirms that both the layout encoder and the language "
        "decoder contribute to the final accuracy. Removing the decoder reduces F1 by 3.1 points, while "
        "removing the encoder reduces it by 5.4 points. This paragraph exists to test paragraph movement detection.")
    if not revised:
        p = doc.add_paragraph()
        p.add_run(move_paragraph_text)

    add_heading(doc, "4 Discussion" if not revised else "4 Discussion and Limitations", 1)
    p = doc.add_paragraph()
    if not revised:
        p.add_run("Our results suggest that combining layout and language signals is beneficial. The method still struggles with handwritten annotations and low-resolution scans. Future work should study domain adaptation and stronger uncertainty estimation.")
    else:
        p.add_run("Our results demonstrate that combining layout and language signals is beneficial. The method still struggles with handwritten annotations and low-resolution scans. Future work should examine domain adaptation, stronger uncertainty estimation, and document-level consistency.")

    if revised:
        # Move the ablation paragraph from Results into the Discussion section.
        moved = doc.add_paragraph(move_paragraph_text)
        set_run(moved.runs[0], bold=False)

    p = doc.add_paragraph()
    p.add_run("The difference between 42 and 45 papers in the updated evaluation is explained by three newly released documents. ")
    p.add_run("All experiments were repeated three times; the reported numbers are medians.")

    if not revised:
        # This paragraph is deleted in the revised version.
        p = doc.add_paragraph()
        p.add_run("A supplementary experiment on historical newspapers achieved mixed results and is omitted from the main table.")

    add_heading(doc, "5 Conclusion", 1)
    p = doc.add_paragraph()
    p.add_run("We presented a lightweight and effective approach for scientific document analysis. Experiments on 42 papers show consistent improvements. 本文的结论是：结构感知的多模态建模值得进一步研究。")

    add_heading(doc, "References", 1)
    refs_old = [
        "Smith, J., Lee, K. (2020). Document analysis at scale. Journal of Document AI, 12(3), 1–18.",
        "Chen, A., Wang, C. (2021). Layout-aware pretraining for scientific papers. In Proceedings of ExampleConf, 45–57.",
        "Brown, T., et al. (2022). Multimodal representations for scholarly documents. arXiv:2201.00001.",
    ]
    refs = list(refs_old)
    if revised:
        refs[0] = "Smith, J., Lee, K. (2020). Document analysis at scale. Journal of Document AI, 12(3), 1–18."
        refs[2] = "Brown, T., et al. (2022). Multimodal representations for scholarly documents. arXiv:2201.00001."
        refs.append("Davis, M., et al. (2024). A new benchmark for scholarly document understanding. In Proceedings of ExampleConf, 101–112.")
    for ref in refs:
        rp = doc.add_paragraph(ref)
        rp.paragraph_format.left_indent = Inches(0.2)
        rp.paragraph_format.first_line_indent = Inches(-0.2)

    tracked = (
        '<w:p><w:r><w:t xml:space="preserve">Revision test: </w:t></w:r>'
        '<w:ins w:id="101" w:author="Reviewer" w:date="2024-01-01T00:00:00Z">'
        '<w:r><w:t xml:space="preserve">inserted text</w:t></w:r></w:ins>'
        '<w:del w:id="102" w:author="Reviewer" w:date="2024-01-01T00:00:00Z">'
        '<w:r><w:delText xml:space="preserve"> deleted text</w:delText></w:r></w:del></w:p>'
    )
    doc.save(path)
    footnote_text = ("A footnote describing dataset licensing and preprocessing details."
                     if not revised else
                     "A revised footnote describing dataset licensing, preprocessing, and de-identification details.")
    comment_texts = [
        "Please clarify the multilingual evaluation protocol." if not revised
        else "The multilingual evaluation protocol is now clarified in Section 2.1.",
        "Check whether this qualitative example is representative." if not revised
        else "The figure was updated with a more representative example.",
    ]
    patch_docx(path, footnotes=[footnote_text], comments=comment_texts, tracked_xml=tracked)


def build_alignment() -> None:
    old_paras = [
        ("Paper title", "Title"),
        ("1 Introduction", "Heading 1"),
        ("Paragraph A remains unchanged and should anchor the alignment.", None),
        ("Paragraph B remains unchanged and should anchor the alignment.", None),
        ("Paragraph C remains unchanged and should anchor the alignment.", None),
        ("Paragraph D remains unchanged and should anchor the alignment.", None),
        ("Paragraph E is moved later in the revised document.", None),
        ("Paragraph F remains unchanged and should anchor the alignment.", None),
    ]
    new_paras = [
        ("Paper title", "Title"),
        ("1 Introduction", "Heading 1"),
        ("Paragraph A remains unchanged and should anchor the alignment.", None),
        ("Paragraph B remains unchanged and should anchor the alignment.", None),
        ("A brand new paragraph inserted after B with enough text to be found.", None),
        ("Paragraph C remains unchanged and should anchor the alignment.", None),
        ("Paragraph F remains unchanged and should anchor the alignment.", None),
        ("Paragraph E is moved later in the revised document.", None),
        ("Paragraph G is a brand new final paragraph.", None),
    ]
    for name, paras in (("alignment_old.docx", old_paras), ("alignment_new.docx", new_paras)):
        doc = base_document(name)
        for text, style in paras:
            if style:
                doc.add_paragraph(text, style=style)
            else:
                doc.add_paragraph(text)
        doc.save(DATA / name)


def build_formatting() -> None:
    old = Document()
    old.add_paragraph("Formatting and whitespace test paragraph with normal text.")
    p = old.add_paragraph("This sentence has important words and a superscript 2 and subscript 2.")
    p.add_run(" Extra space: A  B.")
    old.save(DATA / "format_old.docx")

    new = Document()
    p = new.add_paragraph()
    p.add_run("Formatting and ")
    set_run(p.add_run("whitespace"), bold=True)
    p.add_run(" test paragraph with normal text.")
    p = new.add_paragraph()
    p.add_run("This sentence has ")
    set_run(p.add_run("important"), italic=True)
    p.add_run(" words and a superscript ")
    set_run(p.add_run("2"), superscript=True)
    p.add_run(" and subscript ")
    set_run(p.add_run("2"), subscript=True)
    p.add_run(".")
    p.add_run(" Extra space: A B.")
    p.paragraph_format.left_indent = Inches(0.25)
    new.save(DATA / "format_new.docx")


def build_xml_only() -> None:
    a = Document()
    a.add_paragraph("The same content is represented with a single run.")
    a.add_paragraph("A second paragraph with identical text.")
    a.save(DATA / "xml_only_a.docx")

    b = Document()
    p = b.add_paragraph()
    p.add_run("The same content is ")
    p.add_run("represented with a single run.")
    p2 = b.add_paragraph()
    p2.add_run("A second ")
    p2.add_run("paragraph with identical text.")
    b.core_properties.comments = "Only package metadata differs."
    b.save(DATA / "xml_only_b.docx")


def build_tables() -> None:
    old = Document()
    old.add_paragraph("Table comparison fixture.")
    add_table(old, [
        ["Metric", "Value", "Unit"],
        ["Accuracy", "91.2", "%"],
        ["Latency", "2.0", "s"],
    ])
    old.save(DATA / "table_old.docx")

    new = Document()
    new.add_paragraph("Table comparison fixture.")
    add_table(new, [
        ["Metric", "Value", "Unit"],
        ["Accuracy", "91.8", "%"],
        ["Latency", "1.7", "s"],
        ["Memory", "128", "MB"],
    ])
    new.save(DATA / "table_new.docx")


def build_zh_en() -> None:
    old = Document()
    old.add_paragraph("中英文混合测试段落：本文提出一种新的文档比较方法，能够识别 42 个句子中的细微变化。")
    old.add_paragraph("English sentence with numbers 12.5 mg/kg and punctuation, which should remain aligned.")
    old.add_paragraph("重复内容用于测试段落对齐。")
    old.add_paragraph("重复内容用于测试段落对齐。")
    old.save(DATA / "zh_en_old.docx")

    new = Document()
    new.add_paragraph("中英文混合测试段落：本文提出一种改进的文档比较方法，能够识别 45 个句子中的细微变化。")
    new.add_paragraph("English sentence with numbers 12.5 mg kg⁻¹ and punctuation, which should remain aligned.")
    new.add_paragraph("插入的新段落：这是一个只在新版出现的段落。")
    new.add_paragraph("重复内容用于测试段落对齐。")
    new.add_paragraph("重复内容用于测试段落对齐。")
    new.save(DATA / "zh_en_new.docx")


def build_fields() -> None:
    for name, year, figure, item_id in (
        ("field_old.docx", "2020", "Figure 1", "smith2020"),
        ("field_new.docx", "2021", "Figure 2", "smith2021"),
    ):
        doc = Document()
        p = doc.add_paragraph("Citation field: ")
        add_complex_field(
            p,
            'ADDIN ZOTERO_ITEM CSL_CITATION {"citationID":"CIT-001","citationItems":[{"id":"'
            + item_id
            + '","itemData":{"id":"'
            + item_id
            + '","type":"article-journal","title":"A study"}}],"properties":{"formattedCitation":"(Smith, '
            + year
            + ')"}}',
            f"(Smith, {year})")
        p2 = doc.add_paragraph("Cross reference: ")
        add_complex_field(p2, "REF _RefFigure \\h", figure)
        doc.save(DATA / name)


def build_perf() -> None:
    for name, revised in (("perf_old.docx", False), ("perf_new.docx", True)):
        doc = base_document(name)
        doc.add_heading("Large manuscript performance fixture", level=0)
        doc.add_heading("Abstract", level=1)
        doc.add_paragraph(" ".join([
            "This synthetic manuscript approximates a thirty-page paper and is used only for local performance measurement."
        ] * 20))
        for section in range(1, 9):
            doc.add_heading(f"{section} Section {section}", level=1)
            for paragraph in range(35):
                base = (
                    f"Section {section}, paragraph {paragraph}. "
                    "The proposed pipeline processes scientific documents with a deterministic layout analyzer and a local text comparator. "
                    "We report accuracy, latency, and memory consumption under a controlled desktop environment. "
                    "中英文混合内容用于验证字符级差异和段落对齐的性能表现。 "
                )
                if revised and paragraph % 17 == 3:
                    base = base.replace("deterministic", "fully deterministic").replace("3.5", "4.8")
                p = doc.add_paragraph(base * 2)
                if revised and paragraph % 29 == 5:
                    p.add_run(" A revised sentence was appended to this paragraph for benchmarking.")
        doc.add_heading("References", level=1)
        for i in range(40):
            doc.add_paragraph(f"Reference {i + 1}. Author, A. (2020). A representative paper title. Journal, 1(1), 1–10.")
        doc.save(DATA / name)


def build_invalid_files() -> None:
    (DATA / "corrupt.docx").write_bytes(b"this is not a zip file")
    encrypted = bytes.fromhex("D0CF11E0A1B11AE1") + b"\x00" * 200
    (DATA / "encrypted.docx").write_bytes(encrypted)
    (DATA / "legacy.doc").write_bytes(b"legacy binary document placeholder")
    (DATA / "empty.docx").write_bytes(b"")


def main() -> None:
    reset()
    old_image, new_image = make_images()
    build_paper(DATA / "paper_old.docx", False, old_image, new_image)
    build_paper(DATA / "paper_new.docx", True, old_image, new_image)
    build_alignment()
    build_formatting()
    build_xml_only()
    build_tables()
    build_fields()
    build_zh_en()
    build_perf()
    build_invalid_files()
    print(f"Generated fixtures in {DATA}")
    for path in sorted(DATA.glob("*")):
        print(f"  {path.name:24s} {path.stat().st_size:>8,d} bytes")


if __name__ == "__main__":
    main()
