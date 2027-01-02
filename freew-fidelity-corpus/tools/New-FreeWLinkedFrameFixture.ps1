[CmdletBinding()]
param(
    [string]$Path = (Join-Path $PSScriptRoot '../files/linked-frames.docx'),
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$utf8 = [Text.UTF8Encoding]::new($false)
$w = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$wp = 'http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing'
$a = 'http://schemas.openxmlformats.org/drawingml/2006/main'
$wps = 'http://schemas.microsoft.com/office/word/2010/wordprocessingShape'
$r = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
$rel = 'http://schemas.openxmlformats.org/package/2006/relationships'
$ct = 'http://schemas.openxmlformats.org/package/2006/content-types'

function Frame([int]$Id, [int]$X, [int]$Width, [string]$Content) {
    $cx = $Width * 12700
    $cy = 80 * 12700
    $xEmu = $X * 12700
    @"
<w:drawing><wp:anchor simplePos="0" relativeHeight="$Id" behindDoc="0" locked="0" layoutInCell="1" allowOverlap="1" distT="0" distB="0" distL="0" distR="0">
<wp:simplePos x="0" y="0"/><wp:positionH relativeFrom="page"><wp:posOffset>$xEmu</wp:posOffset></wp:positionH>
<wp:positionV relativeFrom="page"><wp:posOffset>2032000</wp:posOffset></wp:positionV>
<wp:extent cx="$cx" cy="$cy"/><wp:effectExtent l="0" t="0" r="0" b="0"/><wp:wrapNone/>
<wp:docPr id="$Id" name="Frame $Id"/><a:graphic><a:graphicData uri="$wps"><wps:wsp>
<wps:cNvSpPr txBox="1"/><wps:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="$cx" cy="$cy"/></a:xfrm>
<a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:ln><a:solidFill><a:srgbClr val="4472C4"/></a:solidFill></a:ln></wps:spPr>
$Content<wps:bodyPr/></wps:wsp></a:graphicData></a:graphic></wp:anchor></w:drawing>
"@
}

$story = 'A linked story flows through frames of unequal widths. The second frame continues the same editable paragraph rather than repeating the first frame. More words make the continuation visible.'
$owner = '<wps:txbx id="42"><w:txbxContent><w:p><w:r><w:t>' + $story + '</w:t></w:r></w:p></w:txbxContent></wps:txbx>'
$body = '<w:document xmlns:w="' + $w + '" xmlns:wp="' + $wp + '" xmlns:a="' + $a + '" xmlns:wps="' + $wps + '"><w:body>' +
    '<w:p><w:r><w:t>Linked text frame reference</w:t></w:r></w:p><w:p><w:r>' +
    (Frame 1 72 170 $owner) + '</w:r><w:r>' + (Frame 2 275 220 '<wps:linkedTxbx id="42" seq="1"/>') +
    '</w:r></w:p><w:sectPr><w:pgSz w:w="12240" w:h="15840"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440"/></w:sectPr></w:body></w:document>'
$parts = [ordered]@{
    '[Content_Types].xml' = '<Types xmlns="' + $ct + '"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>'
    '_rels/.rels' = '<Relationships xmlns="' + $rel + '"><Relationship Id="rId1" Type="' + $r + '/officeDocument" Target="word/document.xml"/></Relationships>'
    'word/document.xml' = $body
}

if ($Check) {
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
    try {
        if ($zip.Entries.Count -ne $parts.Count) { throw 'Unexpected part count' }
        foreach ($name in $parts.Keys) {
            $entry = $zip.GetEntry($name)
            if ($null -eq $entry) { throw "Missing $name" }
            $reader = [IO.StreamReader]::new($entry.Open(), $utf8)
            try { $actual = $reader.ReadToEnd() } finally { $reader.Dispose() }
            if ($actual -cne $parts[$name]) { throw "Changed $name" }
        }
    } finally { $zip.Dispose() }
} else {
    $stream = [IO.File]::Create($Path)
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $parts.Keys) {
            $entry = $zip.CreateEntry($name)
            $entry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
            $writer = [IO.StreamWriter]::new($entry.Open(), $utf8)
            try { $writer.Write([string]$parts[$name]) } finally { $writer.Dispose() }
        }
    } finally { $zip.Dispose(); $stream.Dispose() }
}
