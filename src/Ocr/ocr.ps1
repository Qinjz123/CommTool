param(
    [ValidateSet("langs", "ocr")][string]$Mode = "ocr",
    [string]$In,
    [string]$Out,
    [string]$Lang
)

# Windows.Media.Ocr bridge for CommTool.
# Output file format (UTF-8, no BOM):
#   #meta ms=233 lines=3 px=760x200
#   x,y,w,h|text
#   ...
# On failure: #error <message>, exit code 1.

$ErrorActionPreference = "Stop"
$utf8 = New-Object System.Text.UTF8Encoding $false

function Write-Out([string]$text) {
    if ($Out) { [System.IO.File]::WriteAllText($Out, $text, $utf8) }
}

try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    [Windows.Media.Ocr.OcrEngine, Windows.Media.Ocr, ContentType = WindowsRuntime] | Out-Null

    if ($Mode -eq "langs") {
        $langs = [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages
        $sb = New-Object System.Text.StringBuilder
        [void]$sb.AppendLine("#meta count=" + ($langs | Measure-Object).Count)
        foreach ($l in $langs) {
            [void]$sb.AppendLine($l.LanguageTag + "|" + $l.DisplayName)
        }
        Write-Out $sb.ToString()
        exit 0
    }

    if (-not $In) { throw "no input" }
    if (-not (Test-Path -LiteralPath $In)) { throw "input not found: $In" }

    [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime] | Out-Null
    [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType = WindowsRuntime] | Out-Null
    [Windows.Globalization.Language, Windows.Globalization, ContentType = WindowsRuntime] | Out-Null

    $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    })[0]

    function Await($op, $type) {
        $m = $asTask.MakeGenericMethod($type)
        $t = $m.Invoke($null, @($op))
        $t.Wait(-1) | Out-Null
        return $t.Result
    }

    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($In)) ([Windows.Storage.StorageFile])
    $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
    $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])

    $engine = $null
    if ($Lang) {
        $language = New-Object Windows.Globalization.Language $Lang
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($language)
        if ($engine -eq $null) { throw "language pack not installed: $Lang" }
    }
    if ($engine -eq $null) {
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
    }
    if ($engine -eq $null) { throw "no OCR engine available" }

    $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
    $sw.Stop()

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("#meta ms=" + $sw.ElapsedMilliseconds + " lines=" + ($result.Lines | Measure-Object).Count +
        " px=" + $bitmap.PixelWidth + "x" + $bitmap.PixelHeight + " lang=" + $engine.RecognizerLanguage.LanguageTag)

    foreach ($line in $result.Lines) {
        foreach ($w in $line.Words) {
            $t = $w.Text
            if (-not $t) { continue }
            $t = $t.Replace("`r", " ").Replace("`n", " ")
            $b = $w.BoundingRect
            [void]$sb.AppendLine("$([int]$b.X),$([int]$b.Y),$([int]$b.Width),$([int]$b.Height)|" + $t)
        }
    }

    Write-Out $sb.ToString()
    exit 0
}
catch {
    $msg = $_.Exception.Message
    if ($_.Exception.InnerException) { $msg = $msg + " " + $_.Exception.InnerException.Message }
    Write-Out ("#error " + $msg)
    exit 1
}
