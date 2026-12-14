"""Create a fictional, metadata-free three-way demo using standard OOXML parts."""
from pathlib import Path
import zipfile, sys
base=Path(sys.argv[1])
base.mkdir(parents=True,exist_ok=False)
main='http://schemas.openxmlformats.org/spreadsheetml/2006/main'
rel='http://schemas.openxmlformats.org/officeDocument/2006/relationships'
pkg='http://schemas.openxmlformats.org/package/2006/relationships'
def write(file,price,total,formula,note):
    with zipfile.ZipFile(file,'x',zipfile.ZIP_DEFLATED) as z:
        z.writestr('[Content_Types].xml','<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>')
        z.writestr('_rels/.rels',f'<Relationships xmlns="{pkg}"><Relationship Id="rId1" Type="{rel}/officeDocument" Target="xl/workbook.xml"/></Relationships>')
        z.writestr('xl/workbook.xml',f'<workbook xmlns="{main}" xmlns:r="{rel}"><sheets><sheet name="价格表" sheetId="1" r:id="rId1"/></sheets></workbook>')
        z.writestr('xl/_rels/workbook.xml.rels',f'<Relationships xmlns="{pkg}"><Relationship Id="rId1" Type="{rel}/worksheet" Target="worksheets/sheet1.xml"/></Relationships>')
        def text(k,v):return f'<c r="{k}" t="inlineStr"><is><t>{v}</t></is></c>'
        head=''.join(text(k+'1',v) for k,v in zip('ABCDE',['品名','数量','单价','总价','审核意见']))
        row=text('A2','样品')+f'<c r="B2"><v>12</v></c><c r="C2"><v>{price}</v></c><c r="D2"><f>{formula}</f><v>{total}</v></c>'+text('E2',note)
        z.writestr('xl/worksheets/sheet1.xml',f'<worksheet xmlns="{main}"><cols><col min="1" max="5" width="20" customWidth="1"/></cols><sheetData><row r="1">{head}</row><row r="2">{row}</row></sheetData></worksheet>')
for i,folder in enumerate(['A-操作前','B-批处理结束','C-当前']):
    p=base/folder
    p.mkdir()
    write(p/'报价.xlsx',3.95 if i else 39.5,47.4 if i else 474,'B2*C2','待审核')
    write(p/'复核.xlsx',39.5,474,'C2*B2' if i else 'B2*C2','审核通过' if i==2 else '待审核')
(base/'试用步骤.txt').write_text("""打开 UndoBot，把 A、C、B 分别拖到第 1、2、3 栏，点开始比较。
双击报价.xlsx，查看 C2 输入值与 D2 公式缓存。勾选原版可恢复整个工作簿。
双击复核.xlsx，查看 D2 公式改写与 E2 后续人工审核。勾选“只看后续变化”只剩 E2。
复核.xlsx 已锁定，交付会保留审核通过的版本。点击预览清单确认。
""",encoding='utf-8-sig')
