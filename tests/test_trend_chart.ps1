$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$root = Split-Path -Parent $PSScriptRoot
$source = [System.IO.File]::ReadAllText((Join-Path $root 'src\Ui\trend_chart.cs'), [System.Text.Encoding]::UTF8)
if (-not ('ResourceTrendPlot' -as [type])) {
    Add-Type -TypeDefinition $source -ReferencedAssemblies PresentationFramework, PresentationCore, WindowsBase, System.Xaml
}
function Assert-Equal($actual, $expected, [string]$message) {
    if ($actual -ne $expected) { throw "$message expected=$expected actual=$actual" }
}
$now = [DateTime]::SpecifyKind([DateTime]'2026-10-28T12:00:00', [DateTimeKind]::Utc)
$plot = New-Object ResourceTrendPlot

# A fixed UTC window includes its endpoints and excludes old or future samples.
$plot.SetSamples([DateTime[]]@($now.AddSeconds(-601), $now.AddSeconds(-600), $now.AddSeconds(-5), $now, $now.AddSeconds(1)), [double[]]@(10,20,30,40,50), $now, 15)
Assert-Equal $plot.SampleCount 3 '600-second window'
Assert-Equal $plot.SegmentCount 2 'The long empty interval must not be connected'
$plot.SetSamples([DateTime[]]@($now.AddSeconds(-600)), [double[]]@(20), $now.AddSeconds(1), 15)
Assert-Equal $plot.SampleCount 0 'Aging must remove the expired sample'

# Missing values break a line even when the time interval is short.
$plot.SetSamples([DateTime[]]@($now.AddSeconds(-20),$now.AddSeconds(-15),$now.AddSeconds(-10),$now.AddSeconds(-5),$now), [double[]]@(10,20,[double]::NaN,30,40), $now, 15)
Assert-Equal $plot.SegmentCount 2 'NaN gap'
$plot.SetSamples([DateTime[]]@($now.AddSeconds(-31),$now.AddSeconds(-16),$now), [double[]]@(10,20,30), $now, 15)
Assert-Equal $plot.SegmentCount 2 '15 seconds connects; 16 seconds breaks'
$plot.SetSamples([DateTime[]]@($now), [double[]]@(42), $now, 15)
Assert-Equal $plot.SampleCount 1 'Single sample'
Assert-Equal $plot.SegmentCount 1 'Single sample must remain drawable'

# Unsorted entries are reordered. The last input at a duplicate time wins.
$plot.SetSamples([DateTime[]]@($now,$now.AddSeconds(-10),$now.AddSeconds(-5),$now.AddSeconds(-5)), [double[]]@(40,10,20,[double]::NaN), $now, 15)
Assert-Equal $plot.SampleCount 3 'Deduplicate timestamps'
Assert-Equal $plot.SegmentCount 2 'Duplicate NaN replaces the original valid value'
$plot.SetSamples([DateTime[]]@($now,$now.AddSeconds(-10),$now.AddSeconds(-5),$now.AddSeconds(-5)), [double[]]@(40,10,[double]::NaN,20), $now, 15)
Assert-Equal $plot.SegmentCount 1 'A replacement valid value reconnects sorted samples'

# The control copies caller buffers and caps unusually frequent input.
$times = [DateTime[]]@($now.AddSeconds(-5),$now)
$values = [double[]]@(10,20)
$plot.SetSamples($times, $values, $now, 15)
$times[0] = $now.AddSeconds(-100)
$values[0] = [double]::NaN
Assert-Equal $plot.SegmentCount 1 'Caller buffer mutation must not affect retained samples'
$denseTimes = [DateTime[]](0..600 | ForEach-Object { $now.AddSeconds(-600 + $_) })
$denseValues = [double[]](0..600 | ForEach-Object { 50 })
$plot.SetSamples($denseTimes, $denseValues, $now, 15)
Assert-Equal $plot.SampleCount 302 'Memory cap'
Assert-Equal $plot.SegmentCount 1 'Dense continuous series'

# Render the actual WPF visual: one dot, two separate lines, and empty state.
# This also exercises geometry creation and Chinese labels on .NET Framework.
$plot.LineBrush = [System.Windows.Media.Brushes]::MediumAquamarine
$plot.GridBrush = [System.Windows.Media.Brushes]::Transparent
$plot.LabelBrush = [System.Windows.Media.Brushes]::Transparent
$plot.Measure((New-Object System.Windows.Size 636,130))
$plot.Arrange((New-Object System.Windows.Rect 0,0,636,130))
function Get-PixelAlpha($bitmap, [int]$x, [int]$y) {
    $pixel = New-Object byte[] 4
    $bitmap.CopyPixels((New-Object System.Windows.Int32Rect $x,$y,1,1), $pixel, 4, 0)
    return [int]$pixel[3]
}
function Render-Plot {
    $plot.UpdateLayout()
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap 636,130,96,96,([System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($plot)
    return $bitmap
}
$singleTimes = [DateTime[]]@($now.AddSeconds(-300))
$singleValues = [double[]]@(50)
$plot.SetSamples($singleTimes, $singleValues, $now, 15)
$singleTimes[0] = $now
$singleValues[0] = [double]::NaN
$bitmap = Render-Plot
if ((Get-PixelAlpha $bitmap 332 65) -eq 0) { throw 'A single sample did not render its dot' }
Assert-Equal (Get-PixelAlpha $bitmap 200 65) 0 'Single sample must not extend backward'
$hover = [ResourceTrendPlot].GetMethod('UpdateHover', [System.Reflection.BindingFlags]'NonPublic,Instance')
$null = $hover.Invoke($plot, [object[]]@([System.Windows.Point]::new(332,65)))
if ($plot.HoverText -notmatch '50[.,]0%') { throw 'Single-sample tooltip must show the retained value' }
$plot.SetSamples([DateTime[]]@($now.AddSeconds(-450),$now.AddSeconds(-440),$now.AddSeconds(-160),$now.AddSeconds(-150)), [double[]]@(50,50,50,50), $now, 15)
$bitmap = Render-Plot
if ((Get-PixelAlpha $bitmap 185 65) -eq 0) { throw 'First segment did not render' }
if ((Get-PixelAlpha $bitmap 475 65) -eq 0) { throw 'Second segment did not render' }
Assert-Equal (Get-PixelAlpha $bitmap 332 65) 0 'No line may bridge the missing interval'
Assert-Equal (Get-PixelAlpha $bitmap 332 80) 0 'No area fill may bridge the missing interval'
$null = $hover.Invoke($plot, [object[]]@([System.Windows.Point]::new(332,65)))
Assert-Equal $plot.HoverText '该时段未采集' 'Hovering a gap must not show the last value'
$plot.SetSamples([DateTime[]]@($now.AddSeconds(-305),$now.AddSeconds(-300),$now.AddSeconds(-295)), [double[]]@(50,[double]::NaN,50), $now, 15)
$bitmap = Render-Plot
Assert-Equal (Get-PixelAlpha $bitmap 332 65) 0 'NaN must leave a visible gap'
$null = $hover.Invoke($plot, [object[]]@([System.Windows.Point]::new(332,65)))
Assert-Equal $plot.HoverText '该时段未采集' 'NaN hover'
$plot.SetSamples([DateTime[]]@(), [double[]]@(), $now, 15)
$null = Render-Plot
Assert-Equal $plot.SegmentCount 0 'Empty state'
$plot.EmptyMessage = 'GPU 数据不可用'
$null = Render-Plot
$null = $hover.Invoke($plot, [object[]]@([System.Windows.Point]::new(332,65)))
Assert-Equal $plot.HoverText 'GPU 数据不可用' 'GPU error placeholder and hover use the same reason'
Assert-Equal $plot.SampleCount 0 'Empty message never invents samples'
$plot.EmptyMessage = $null
$null = $hover.Invoke($plot, [object[]]@([System.Windows.Point]::new(332,65)))
Assert-Equal $plot.HoverText '等待采样' 'Removing a custom reason restores default waiting text'
Write-Output 'PASS: 窗口裁剪、断线分段、排序去重、内存上限和实际绘制均通过。'
