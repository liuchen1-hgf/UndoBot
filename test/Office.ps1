param([Parameter(Mandatory=$true)][string]$Root,[ValidateSet('create','process','review','verify')][string]$Phase='create')
$ErrorActionPreference='Stop'
$Root=(Resolve-Path -LiteralPath $Root).Path
$sheetPath=Join-Path $Root '商品报价.xlsx'
$docPath=Join-Path $Root '交付说明.docx'
if($Phase -eq 'create'){
    if((Test-Path $sheetPath) -or (Test-Path $docPath)){throw 'Choose a fresh fixture folder.'}
    if(-not (Test-Path (Join-Path (Split-Path $Root) '.undobot-fixture'))){throw 'Missing test marker'}
}
if($Phase -ne 'verify' -and -not (Test-Path (Join-Path (Split-Path $Root) '.undobot-fixture'))){throw 'Only generated fixtures may be edited'}
$excel=$null
$word=$null
$book=$null
$document=$null
try{
    if($Phase -ne 'review'){
        $excel=New-Object -ComObject Excel.Application
        $excel.Visible=$false
        $excel.DisplayAlerts=$false
        if($Phase -eq 'create'){
            $book=$excel.Workbooks.Add()
            $sheet=$book.Worksheets.Item(1)
            $sheet.Name='价格表'
            $sheet.Range('A1').Value2='产品'
            $sheet.Range('B1').Value2='数量'
            $sheet.Range('C1').Value2='单价'
            $sheet.Range('D1').Value2='总价'
            $sheet.Range('A2').Value2='样品'
            $sheet.Range('B2').Value2=12.0
            $sheet.Range('C2').Value2=39.5
            $sheet.Range('D2').Formula='=B2*C2'
            $sheet.Range('A1:D1').Font.Bold=$true
            $book.SaveAs($sheetPath,51)
        }else{
            $book=$excel.Workbooks.Open($sheetPath,0,($Phase -eq 'verify'))
            $sheet=$book.Worksheets.Item(1)
            if($Phase -eq 'process'){
                $sheet.Range('C2').Value2=3.95
                $book.Save()
            }elseif($sheet.Range('D2').Formula -ne '=B2*C2' -or $sheet.Range('D2').Value2 -ne 474 -or $sheet.Range('C2').Value2 -ne 39.5){throw 'Restored workbook mismatch'}
        }
        Write-Output ("Excel {0} {1} C2={2} D2={3} formula={4}" -f $excel.Version,$Phase,$sheet.Range('C2').Value2,$sheet.Range('D2').Value2,$sheet.Range('D2').Formula)
        $book.Close($false)
        $book=$null
        $excel.Quit()
        $excel=$null
    }
    $word=New-Object -ComObject Word.Application
    $word.Visible=$false
    $word.DisplayAlerts=0
    if($Phase -eq 'create'){
        $document=$word.Documents.Add()
        $document.Content.Text='交付说明：首版，待复核。'
        $document.SaveAs2($docPath,16)
    }else{
        $document=$word.Documents.Open($docPath,$false,($Phase -eq 'verify'),$false)
        if($Phase -eq 'process'){$document.Content.Text='交付说明：批处理完成，待复核。';$document.Save()}
        if($Phase -eq 'review'){$document.Content.Text='交付说明：审核通过，保留第三版。';$document.Save()}
        if($Phase -eq 'verify' -and $document.Content.Text.Trim() -ne '交付说明：审核通过，保留第三版。'){throw 'Word mismatch'}
    }
    Write-Output ("Word {0} {1} text={2}" -f $word.Version,$Phase,$document.Content.Text.Trim())
}finally{
    if($book){$book.Close($false)}
    if($excel){$excel.Quit()}
    if($document){$document.Close($false)}
    if($word){$word.Quit()}
}
