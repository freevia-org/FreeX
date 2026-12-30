[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../files/section-note-reference'),
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$utf8 = [System.Text.UTF8Encoding]::new($false)
$w = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$r = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
$rel = 'http://schemas.openxmlformats.org/package/2006/relationships'
$ct = 'http://schemas.openxmlformats.org/package/2006/content-types'

function Paragraph([string]$Text) {
    $escaped = [System.Security.SecurityElement]::Escape($Text)
    "<w:p><w:r><w:t>$escaped</w:t></w:r></w:p>"
}

function NoteParagraph([string]$Text, [int]$Id) {
    $escaped = [System.Security.SecurityElement]::Escape($Text)
    "<w:p><w:r><w:t>$escaped</w:t></w:r><w:r><w:footnoteReference w:id=`"$Id`"/></w:r></w:p>"
}

function Section([int]$Width, [int]$Height, [string]$Orientation, [string]$HeaderId) {
    "<w:sectPr><w:headerReference w:type=`"default`" r:id=`"$HeaderId`"/><w:type w:val=`"nextPage`"/>" +
    "<w:pgSz w:w=`"$Width`" w:h=`"$Height`" w:orient=`"$Orientation`"/>" +
    '<w:pgMar w:top="1080" w:right="1080" w:bottom="1080" w:left="1080" w:header="540" w:footer="540" w:gutter="0"/></w:sectPr>'
}

function TableXml([string]$CellContent, [int]$Width) {
    '<w:tbl><w:tblPr><w:tblW w:w="' + $Width + '" w:type="dxa"/><w:tblBorders>' +
    '<w:top w:val="single" w:sz="8"/><w:left w:val="single" w:sz="8"/>' +
    '<w:bottom w:val="single" w:sz="8"/><w:right w:val="single" w:sz="8"/>' +
    '</w:tblBorders></w:tblPr><w:tblGrid><w:gridCol w:w="' + $Width +
    '"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w="' + $Width +
    '" w:type="dxa"/></w:tcPr>' + $CellContent + '</w:tc></w:tr></w:tbl>'
}

function PackageParts([string]$Body, [bool]$Headers, [bool]$Notes) {
    $types = '<Types xmlns="' + $ct + '"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>' +
        '<Default Extension="xml" ContentType="application/xml"/>' +
        '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>'
    $relationships = '<Relationships xmlns="' + $rel + '">'
    $parts = [ordered]@{
        '_rels/.rels' = '<Relationships xmlns="' + $rel + '"><Relationship Id="rId1" Type="' + $r + '/officeDocument" Target="word/document.xml"/></Relationships>'
        'word/document.xml' = '<w:document xmlns:w="' + $w + '" xmlns:r="' + $r + '"><w:body>' + $Body + '</w:body></w:document>'
    }
    if ($Headers) {
        foreach ($n in 1, 2) {
            $types += '<Override PartName="/word/header' + $n + '.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml"/>'
            $relationships += '<Relationship Id="h' + $n + '" Type="' + $r + '/header" Target="header' + $n + '.xml"/>'
            $parts["word/header$n.xml"] = '<w:hdr xmlns:w="' + $w + '">' + (Paragraph "Section $n header") + '</w:hdr>'
        }
    }
    if ($Notes) {
        $types += '<Override PartName="/word/footnotes.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml"/>'
        $relationships += '<Relationship Id="notes" Type="' + $r + '/footnotes" Target="footnotes.xml"/>'
        $parts['word/footnotes.xml'] = '<w:footnotes xmlns:w="' + $w + '">' +
            '<w:footnote w:type="separator" w:id="-1"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>' +
            '<w:footnote w:type="continuationSeparator" w:id="0"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>' +
            '<w:footnote w:id="1"><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t> Body note.</w:t></w:r></w:p></w:footnote>' +
            '<w:footnote w:id="2"><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t> Nested cell note.</w:t></w:r></w:p></w:footnote></w:footnotes>'
    }
    $parts['[Content_Types].xml'] = $types + '</Types>'
    if ($Headers -or $Notes) {
        $parts['word/_rels/document.xml.rels'] = $relationships + '</Relationships>'
    }
    return $parts
}

function CreatePackage($Parts) {
    $stream = [IO.MemoryStream]::new()
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        foreach ($name in $Parts.Keys) {
            $entry = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
            $writer = [IO.StreamWriter]::new($entry.Open(), $utf8)
            try { $writer.Write([string]$Parts[$name]) } finally { $writer.Dispose() }
        }
    }
    finally { $zip.Dispose() }
    $bytes = $stream.ToArray()
    $stream.Dispose()
    return ,$bytes
}

$portrait = Section 12240 15840 'portrait' 'h1'
$landscape = Section 15840 12240 'landscape' 'h2'
$mixed = (Paragraph 'Portrait section') + '<w:p><w:pPr>' + $portrait + '</w:pPr></w:p>' +
    (Paragraph 'Landscape section') + $landscape
$nested = TableXml ((NoteParagraph 'Nested cell reference' 2)) 3600
$outer = TableXml ((Paragraph 'Outer cell before') + $nested + (Paragraph 'Outer cell after')) 7200
$notes = (NoteParagraph 'Body reference' 1) + $outer +
    '<w:sectPr><w:pgSz w:w="12240" w:h="15840"/><w:pgMar w:top="1080" w:right="1080" w:bottom="1080" w:left="1080" w:header="540" w:footer="540" w:gutter="0"/></w:sectPr>'
$combined = (NoteParagraph 'First section reference' 1) + '<w:p><w:pPr>' + $portrait + '</w:pPr></w:p>' +
    $outer + $landscape
$fixtures = [ordered]@{
    'mixed-section-geometry.docx' = (PackageParts $mixed $true $false)
    'nested-table-footnotes.docx' = (PackageParts $notes $false $true)
    'mixed-section-nested-notes.docx' = (PackageParts $combined $true $true)
}

if (-not $Check) { $null = [IO.Directory]::CreateDirectory($OutputDirectory) }
foreach ($name in $fixtures.Keys) {
    $path = Join-Path $OutputDirectory $name
    $bytes = CreatePackage $fixtures[$name]
    if ($Check) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing fixture: $name" }
        # Compare part contents rather than compression bytes across .NET versions.
        $actual = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $path).Path)
        try {
            if ($actual.Entries.Count -ne $fixtures[$name].Count) { throw "Unexpected part count: $name" }
            foreach ($part in $fixtures[$name].Keys) {
                $entry = $actual.GetEntry($part)
                if ($null -eq $entry) { throw "Missing part: $name/$part" }
                $reader = [IO.StreamReader]::new($entry.Open(), $utf8)
                try { $content = $reader.ReadToEnd() } finally { $reader.Dispose() }
                if ($content -cne $fixtures[$name][$part]) { throw "Part differs: $name/$part" }
            }
        }
        finally { $actual.Dispose() }
    }
    else { [IO.File]::WriteAllBytes($path, $bytes) }
    Write-Host "Verified/generated $name"
}
