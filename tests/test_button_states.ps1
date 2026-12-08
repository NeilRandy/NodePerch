param([Parameter(Mandatory=$true)][string]$RuntimeDirectory, [string]$PreviewPath)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Xaml
Add-Type -Path (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll')
$window=[NodePerchApp.Product]::LoadView('dashboard.xaml')
$editor=[NodePerchApp.Product]::LoadView('add_target.xaml')
$page=$window.FindName('ConnectionPage')
$page.Content=$editor
$page.Visibility='Visible'
$window.FindName('DashboardPage').Visibility='Collapsed'
$canvas=$window.Content
$mouse=[Windows.UIElement].GetField('IsMouseOverPropertyKey','Static,NonPublic').GetValue($null)
$press=[Windows.Controls.Primitives.ButtonBase].GetField('IsPressedPropertyKey','Static,NonPublic').GetValue($null)
$checks=0
function Check($ok,$label){if(!$ok){throw $label};$script:checks++}
function Label($text,$ink,$size){
    $label=New-Object Windows.Controls.TextBlock
    $label.Text=$text
    $label.FontFamily=[Windows.Media.FontFamily]'Microsoft YaHei UI'
    $label.Foreground=$ink
    $label.FontSize=$size
    $label.VerticalAlignment='Center'
    $label.HorizontalAlignment='Center'
    $label
}
$sheet=New-Object Windows.Controls.StackPanel
try {
    foreach($theme in 'light','dark'){
        [NodePerchApp.DashboardTheme]::Apply($window,$theme)
        $canvas.Measure([Windows.Size]::new(1200,850))
        $canvas.Arrange([Windows.Rect]::new(0,0,1200,850))
        $canvas.UpdateLayout()
        $back=$editor.FindName('BackButton')
        Check ($back.ActualWidth -eq 34 -and $back.Content.Width -eq 7 -and [Math]::Abs($back.Content.ActualHeight-11) -le 1) 'Back chevron dimensions'
        Check ($null -eq [Windows.Controls.Primitives.LayoutInformation]::GetLayoutClip($back.Content)) 'Back arrow must fit without clipping'
        $roles=@(
            @($back,'Surface','Hover','Pressed','Text'),
            @($editor.FindName('RefreshSshButton'),'Selection','TonalHover','TonalPressed','Text'),
            @($editor.FindName('ConnectTargetButton'),'Accent','PrimaryHover','PrimaryPressed','AccentText'))
        $section=New-Object Windows.Controls.StackPanel
        $section.Background=$window.Resources['Bg']
        $title=if($theme -eq 'light'){'日间模式'}else{'夜间模式'}
        $head=Label $title $window.Resources['Text'] 17
        $head.Margin=[Windows.Thickness]::new(0,10,0,4)
        [void]$section.Children.Add($head)
        $rows=New-Object Windows.Controls.Primitives.UniformGrid
        $rows.Columns=4
        foreach($caption in '默认','鼠标悬停','按下','禁用'){
            [void]$rows.Children.Add((Label $caption $window.Resources['Muted'] 13))
        }
        foreach($role in $roles){
            $b=$role[0]
            $b.ApplyTemplate() | Out-Null
            $frame=$b.Template.FindName('Frame',$b)
            $body=$b.Template.FindName('ButtonBody',$b)
            $wasEnabled=$b.IsEnabled
            foreach($state in 0..3){
                $b.IsEnabled=$state -ne 3
                $b.SetValue($mouse,($state -gt 0))
                $b.SetValue($press,($state -eq 2))
                $canvas.UpdateLayout()
                $key=if($state -eq 3){$role[1]}else{$role[$state+1]}
                $expected=if($key){$window.Resources[$key].Color}else{[Windows.Media.Colors]::Transparent}
                Check ($frame.Background.Color -eq $expected -and $b.Foreground.Color -eq $window.Resources[$role[4]].Color) "$theme $($b.Name) state $state brush"
                Check ($body.Opacity -eq $(if($state -eq 3){0.4}else{1})) "$theme $($b.Name) state $state opacity"
                if($PreviewPath){
                    $w=[int][Math]::Ceiling($b.ActualWidth);$h=[int][Math]::Ceiling($b.ActualHeight)
                    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($w,$h,96,96,[Windows.Media.PixelFormats]::Pbgra32)
                    $bitmap.Render($body)
                    $image=New-Object Windows.Controls.Image
                    $image.Source=$bitmap;$image.Stretch='None'
                    $image.HorizontalAlignment='Center';$image.VerticalAlignment='Center'
                    [void]$rows.Children.Add($image)
                }
            }
            $b.SetValue($press,$false);$b.SetValue($mouse,$false);$b.IsEnabled=$wasEnabled
        }
        $rows.Height=170
        [void]$section.Children.Add($rows)
        [void]$sheet.Children.Add($section)
    }
    if($PreviewPath){
        $sheet.Measure([Windows.Size]::new(560,1000))
        $height=[int][Math]::Ceiling($sheet.DesiredSize.Height)
        $sheet.Arrange([Windows.Rect]::new(0,0,560,$height));$sheet.UpdateLayout()
        $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new(560,$height,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($sheet)
        $encoder=New-Object Windows.Media.Imaging.PngBitmapEncoder
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $stream=[IO.File]::Create($PreviewPath)
        try{$encoder.Save($stream)}finally{$stream.Dispose()}
    }
    $page.Visibility='Collapsed'
    $window.FindName('DashboardPage').Visibility='Visible'
    $window.FindName('OverviewArea').Visibility='Visible'
    $hosts=$window.FindName('HostList')
    $hosts.ItemsSource[0].Collection=@([pscustomobject]@{Name='Test A';ShortName='A'},[pscustomobject]@{Name='Test B';ShortName='B'})
    $hosts.SelectedIndex=0
    $canvas.UpdateLayout()
    $window.FindName('HostToolsClip').IsEnabled=$true
    $overview=$window.FindName('OverviewButton')
    $add=$window.FindName('AddTargetButton')
    foreach($theme in 'light','dark','light'){
        [void][NodePerchApp.DashboardTheme]::Apply($window,$theme)
        $canvas.UpdateLayout()
        $rail=$window.FindName('ToolbarShell')
        Check ($rail.Background -eq $window.Resources['ToolbarSurface']) "$theme toolbar follows the active theme"
        foreach($name in 'ToggleSidebar','CollaborationButton','ReconnectButton','ThemeToggle','AboutButton'){
            $tool=$window.FindName($name)
            $tool.ApplyTemplate() | Out-Null
            $glyph=$tool.Template.FindName('Glyph',$tool)
            $label=[Windows.Automation.AutomationProperties]::GetName($tool)
            Check ($tool.Content -is [Windows.Shapes.Path] -and $label -and $null -eq $tool.ToolTip) "$theme $name has an accessible icon without a popup"
            Check (-not [Windows.Controls.ToolTipService]::GetIsEnabled($tool)) "$theme $name tooltip disabled"
            $tool.SetValue($mouse,$true)
            Check ([NodePerchApp.PointerMotion]::GetState($glyph) -eq 'Hover' -and $glyph.Effect -and $tool.Background.Color.A -eq 0) "$theme $name hover lifts just the glyph"
            $tool.SetValue($press,$true)
            Check ([NodePerchApp.PointerMotion]::GetState($glyph) -eq 'Pressed' -and $null -eq $glyph.Effect) "$theme $name press removes glyph shadow"
            $tool.SetValue($press,$false);$tool.SetValue($mouse,$false)
            Check ([NodePerchApp.PointerMotion]::GetState($glyph) -eq 'Idle' -and $null -eq $glyph.Effect) "$theme $name releases the glyph"
        }
        $light=$window.FindName('OverviewIconLight')
        Check ($light.Fill -eq $window.Resources['Accent'] -and $light.Data -eq $window.FindResource('IconOverview')) "$theme overview has a theme-colored four-tile fill"
        Check ($add.Background.Color.A -eq 0 -and $null -eq $add.Effect -and $hosts.Items[2] -eq $window.FindName('AddTargetRow')) "$theme add action is the quiet last row"
        $overview.SetValue($mouse,$true)
        $add.SetValue($mouse,$true)
        Check ([NodePerchApp.PointerMotion]::GetState($window.FindName('OverviewGlyphFace')) -eq 'Hover' -and $null -eq $overview.Template.FindName('Mark',$overview)) "$theme overview hover"
        Check ($null -eq $add.Template.FindName('Frame',$add) -and $null -eq $overview.Template.FindName('Frame',$overview) -and
               [NodePerchApp.PointerMotion]::GetState($window.FindName('AddGlyphFace')) -eq 'Hover') "$theme add and overview hover uses only the icon"
        foreach($i in 0,1){
            $row=$hosts.ItemContainerGenerator.ContainerFromIndex($i)
            $nav=$row.Template.FindName('HostRowButton',$row)
            $nav.SetValue($mouse,$true)
            Check ($null -eq $nav.Template.FindName('Frame',$nav) -and $nav.Background.Color.A -eq 0 -and $null -eq $nav.Effect) "$theme host row has no hover wash or halo"
            Check ($row.ActualHeight -eq 54 -and $nav.ClickMode -eq 'Release') "$theme row height and release behavior"
            Check ($null -eq $nav.Template.FindName('Mark',$nav) -and $null -eq $window.FindName('SidebarMarkLayer')) "$theme selection is contained inside the icon"
            $nav.SetValue($press,$true)
            Check ($hosts.SelectedIndex -eq 0 -and $light.Opacity -eq 0) "$theme holding a different row preserves selection"
            $nav.SetValue($press,$false);$nav.SetValue($mouse,$false)
        }
        $overview.SetValue($mouse,$false);$add.SetValue($mouse,$false)
    }
    $panel=$window.FindName('OverviewCards')
    foreach($i in 1,2){[void]$panel.Children.Add([NodePerchApp.Product]::LoadView('overview_card.xaml'))}
    foreach($width in 1100,1235,1236,1571,1572,1920,1572,1571,1236,1235,1100){
        $canvas.Measure([Windows.Size]::new($width,900))
        $canvas.Arrange([Windows.Rect]::new(0,0,$width,900))
        $canvas.UpdateLayout()
        $expectedWidth=($panel.ActualWidth-16)/2
        foreach($card in $panel.Children){
            Check ([Math]::Abs($card.ActualWidth-$expectedWidth) -le 1) "Two hosts fill the row at width $width"
        }
        Write-Output "Viewport $width / card $($panel.Children[0].ActualWidth)"
    }
    $panel.Children.RemoveAt(1)
    $canvas.UpdateLayout()
    Check ($panel.Children[0].ActualWidth -eq $panel.ActualWidth) 'One remaining host uses one column'
    foreach($i in 2..5){[void]$panel.Children.Add([NodePerchApp.Product]::LoadView('overview_card.xaml'))}
    $canvas.UpdateLayout()
    Check ($panel.Children[2].TranslatePoint([Windows.Point]::new(0,0),$panel).Y -gt 0) 'Extra hosts wrap when two columns fit'
    Write-Output "PASS: $checks button state checks"
} finally {$window.Close()}
