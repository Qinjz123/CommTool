param(
    [Parameter(Mandatory = $true)][string]$In,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Pages = "all",
    [int]$Dpi = 150,
    [int]$MaxW = 0,
    [string]$Prefix = "p"
)

# Windows.Data.Pdf render bridge for CommTool (Windows 10 10240+).
# Renders selected pages to PNG files in OutDir named <Prefix>_<page:0000>.png.
# Stdout lines: OK|page|w|h ; ERR|message

$ErrorActionPreference = "Stop"

function Fail([string]$msg) {
    Write-Output ("ERR|" + $msg)
    exit 1
}

try {
    if (-not (Test-Path -LiteralPath $In)) { Fail "input not found" }
    if (-not (Test-Path -LiteralPath $OutDir)) { [void](New-Item -ItemType Directory -Force -Path $OutDir) }

    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime] | Out-Null
    [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType = WindowsRuntime] | Out-Null
    [Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType = WindowsRuntime] | Out-Null
    [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime] | Out-Null

    $asOp = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    })[0]
    $asAct = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction'
    })[0]

    function AwaitOp($op, $type) {
        $m = $asOp.MakeGenericMethod($type)
        $t = $m.Invoke($null, @($op))
        $t.Wait(-1) | Out-Null
        return $t.Result
    }
    function AwaitAct($act) {
        $t = $asAct.Invoke($null, @($act))
        $t.Wait(-1) | Out-Null
    }

    $file = AwaitOp ([Windows.Storage.StorageFile]::GetFileFromPathAsync($In)) ([Windows.Storage.StorageFile])
    $doc = AwaitOp ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($file)) ([Windows.Data.Pdf.PdfDocument])
    $count = [int]$doc.PageCount
    if ($count -le 0) { Fail "pdf has no pages" }

    $list = New-Object System.Collections.Generic.List[int]
    if (-not $Pages -or $Pages -eq "all") {
        for ($i = 1; $i -le $count; $i++) { $list.Add($i) }
    } else {
        foreach ($part in $Pages.Split(',')) {
            $t = $part.Trim()
            if (-not $t) { continue }
            if ($t.Contains("-")) {
                $ab = $t.Split('-')
                if ($ab.Length -eq 2) {
                    $a = 0; $b = 0
                    if ([int]::TryParse($ab[0], [ref]$a) -and [int]::TryParse($ab[1], [ref]$b)) {
                        if ($a -gt $b) { $tmp = $a; $a = $b; $b = $tmp }
                        for ($i = $a; $i -le $b; $i++) { if ($i -ge 1 -and $i -le $count) { $list.Add($i) } }
                    }
                }
            } else {
                $a = 0
                if ([int]::TryParse($t, [ref]$a) -and $a -ge 1 -and $a -le $count) { $list.Add($a) }
            }
        }
    }
    if ($list.Count -eq 0) { Fail "no valid pages" }

    foreach ($pn in $list) {
        $page = $doc.GetPage([uint32]($pn - 1))
        $sw = [double]$page.Size.Width
        $sh = [double]$page.Size.Height
        if ($sw -le 0 -or $sh -le 0) { continue }
        $k = 0.0
        if ($MaxW -gt 0) { $k = $MaxW / $sw } else { $k = $Dpi / 96.0 }
        $pw = [uint32][Math]::Max(1, [Math]::Round($sw * $k))
        $ph = [uint32][Math]::Max(1, [Math]::Round($sh * $k))
        $opts = New-Object Windows.Data.Pdf.PdfPageRenderOptions
        $opts.DestinationWidth = $pw
        $opts.DestinationHeight = $ph
        $stream = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
        try {
            AwaitAct ($page.RenderToStreamAsync($stream, $opts))
            $stream.Seek(0)
            $inStream = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream.GetInputStreamAt(0))
            $outPath = Join-Path $OutDir ($Prefix + "_" + $pn.ToString("0000") + ".png")
            $fs = [System.IO.File]::Create($outPath)
            try { $inStream.CopyTo($fs) } finally { $fs.Close(); $inStream.Close() }
            Write-Output ("OK|" + $pn + "|" + $pw + "|" + $ph)
        } finally {
            $stream.Dispose()
        }
    }
    exit 0
}
catch {
    $msg = $_.Exception.Message
    if ($_.Exception.InnerException) { $msg = $msg + " " + $_.Exception.InnerException.Message }
    $msg = $msg.Replace("`r", " ").Replace("`n", " ")
    Write-Output ("ERR|" + $msg)
    exit 1
}
