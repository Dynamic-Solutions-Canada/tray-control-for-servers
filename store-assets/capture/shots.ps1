<#
Tray Control for Servers Store captures, one listing locale per run (ASCII only; the guest's Windows
PowerShell 5.1 reads a file without a byte order mark as ANSI).

The real desktop around the focused window or the tray flyout, with the sample servers in demo/. Run in the guest's desktop session with the windows-build-tools app-test
helpers, after screenshot-desktop.ps1 -Mode Prepare, with Windows already in the locale's display
language. app_test_ui passes no arguments, so run it through app_test_run, which does:
app_test_run '& C:\apptest\shots.ps1 -Locale de-DE' (store-assets/README.md, "Localized captures", has
every step). One run captures one locale; capture-locale.sh runs it once per language, after the
host has switched Windows' display language and restarted the guest. Saves to
C:\apptest\out\<Locale>\, named as in store-assets/manifest.json; the kit's renderer crops the captures
using their .json sidecars.

The sample servers' names stay as they are in every language, so there is no per-locale fixture. Every
element is found by its automation ID or the tray tooltip's app name, never by translated text. Lengths
are written in logical pixels (the 1920 x 1080 desktop) and multiplied by the display scale, because UI
Automation, the cursor and the window helpers all work in physical pixels.
#>
param(
    # The listing locale to capture, such as de-DE: the app's language and the output folder.
    [Parameter(Mandatory)] [string]$Locale,

    # The display scale the guest runs at, in percent. Store captures use 200 (3840 x 2160).
    [ValidateSet(100, 200)] [int]$DisplayScale = 200
)
$ErrorActionPreference = 'Stop'
. C:\apptest\ui-lib.ps1

$outDir = Join-Path $UiOut $Locale
New-Item $outDir -ItemType Directory -Force | Out-Null
$log = Join-Path $outDir 'shots.txt'
Set-Content $log "shots $Locale $(Get-Date -Format o)"

<# Append a line to this locale's log. #>
function Note([string]$Message) {
    Add-Content $log $Message
}

# Physical pixels per logical pixel.
$px = $DisplayScale / 100

<# A logical length or coordinate in physical pixels. #>
function P([double]$Logical) {
    [int]($Logical * $px)
}

# The helpers gained Find-ById for the localized captures; keep the script usable with an older copy.
if (-not (Get-Command Find-ById -ErrorAction SilentlyContinue)) {
    function Find-ById($Element, [string]$AutomationId, [string]$Type = $null) {
        $cond = New-Object System.Windows.Automation.PropertyCondition($UiA::AutomationIdProperty, $AutomationId)
        $Element.FindAll('Descendants', $cond) |
            Where-Object { -not $Type -or $_.Current.ControlType.ProgrammaticName -eq "ControlType.$Type" } |
            Select-Object -First 1
    }
}

# A process that is not DPI aware sees a virtualized 1920 x 1080 screen, and every click and window
# size here would be off by the scale.
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
if ($bounds.Width -ne (P 1920)) {
    throw "The screen reads $($bounds.Width) wide, expected $(P 1920) at $DisplayScale%: set the scale first, or the process is not DPI aware"
}

# ---- The app and its language ------------------------------------------------------------------------

$pkg = Get-AppxPackage '*TrayControlForServers*' | Select-Object -First 1
if (-not $pkg) { throw 'Tray Control for Servers is not installed' }
$aumid = "$($pkg.PackageFamilyName)!App"
$dataDir = Join-Path $env:LOCALAPPDATA "Packages\$($pkg.PackageFamilyName)\LocalCache\Roaming\TrayControlForServers"

<#
Put the sample servers in place: the SSH config, their figures, and a settings.json with the app's
language set to the locale, every server but staging in the list, and checks for newer images on (the
sample servers answer them, so nothing is contacted). The app is not running, so it reads them at its next
start.
#>
function Set-SampleData {
    $utf8 = New-Object Text.UTF8Encoding $false
    New-Item "$HOME\.ssh", $dataDir -ItemType Directory -Force | Out-Null
    Copy-Item C:\apptest\ssh-config "$HOME\.ssh\config" -Force
    Copy-Item C:\apptest\capture-demo.json (Join-Path $dataDir 'capture-demo.json') -Force
    $settings = [ordered]@{ SchemaVersion = 0; Language = $Locale; CheckImageUpdates = $true; Servers = @('web', 'database', 'media', 'backup' | ForEach-Object { @{ Name = $_ } }) }
    [IO.File]::WriteAllText((Join-Path $dataDir 'settings.json'), ($settings | ConvertTo-Json -Depth 6), $utf8)
    Note "app language: $Locale"
}

# ---- Windows and input -------------------------------------------------------------------------------

<# The tray flyout: the app window that holds the flyout header, or $null. #>
function Get-Flyout {
    Get-AppWindows TrayControlForServers |
        Where-Object { $_.Current.BoundingRectangle.X -gt -1000 -and (Find-ById $_ 'FlyoutHeader') } |
        Select-Object -First 1
}

<# The details window: an on-screen app window wider than 500 logical pixels that is not the flyout. #>
function Get-DetailsWindow {
    Get-AppWindows TrayControlForServers |
        Where-Object {
            $r = $_.Current.BoundingRectangle
            $r.Width -gt (P 500) -and $r.X -gt -1000 -and -not (Find-ById $_ 'FlyoutHeader')
        } |
        Select-Object -First 1
}

<# Click a spot inside an element that holds no control (logical offsets), so no focus rectangle or hover shows. #>
function Clear-Focus($Element, [int]$DX, [int]$DY) {
    $b = $Element.Current.BoundingRectangle
    [UiNative]::SetCursorPos([int]($b.X + (P $DX)), [int]($b.Y + (P $DY))) | Out-Null
    Start-Sleep -Milliseconds 200
    [UiNative]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    [UiNative]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}

<# Move the pointer to the top centre, away from anything with a hover state. #>
function Park-Pointer {
    [UiNative]::SetCursorPos((P 960), (P 20)) | Out-Null
    Start-Sleep -Milliseconds 500
}

<# Open the tray flyout by clicking the tray icon; returns the flyout window. #>
function Open-Flyout {
    # The tooltip starts with the app's name, which is not translated. A first launch right after the
    # install can register its icon late, so look again for up to 30 s before giving up.
    $icon = $null
    for ($i = 0; $i -lt 10 -and -not $icon; $i++) {
        if ($i -gt 0) { Start-Sleep -Seconds 3 }
        $icon = Find-TrayIcon 'Tray Control for Servers'
    }
    if (-not $icon) { throw 'no Tray Control for Servers tray icon' }
    Invoke-Click $icon
    $f = $null
    for ($i = 0; $i -lt 10 -and -not $f; $i++) {
        Start-Sleep -Milliseconds 500
        $f = Get-Flyout
    }
    if (-not $f) { throw 'the flyout did not open' }
    Start-Sleep -Seconds 1
    $f
}

<# Save a capture under this locale's folder, and log the window's frame. #>
function Save-LocaleCapture([string]$Name, $Window) {
    Save-DesktopCapture "$Locale\$Name" $Window | Out-Null
    Note "$Name frame: $((Get-WindowFrame $Window) | ConvertTo-Json -Compress)"
}

<#
Move this build's tray icon out of the overflow and onto the taskbar. Windows registers the icon some
time after a first launch, so wait up to 30 s for it; without this, the tray capture would lack the icon.
#>
function Show-TrayIcon {
    for ($i = 0; $i -lt 30; $i++) {
        $icons = Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' |
            Where-Object { (Get-ItemProperty $_.PSPath).ExecutablePath -like '*TrayControlForServers*' }
        if ($icons) {
            $icons | ForEach-Object { Set-ItemProperty $_.PSPath IsPromoted 1 }
            return
        }
        Start-Sleep -Seconds 1
    }
    throw 'Windows never registered the tray icon'
}

# ---- Launch ------------------------------------------------------------------------------------------

Get-Process TrayControlForServers -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2
Set-SampleData
Start-Process "shell:AppsFolder\$aumid"
Start-Sleep -Seconds 8

Show-TrayIcon
Start-Sleep -Seconds 3

# A launch from Start opens the details window; close it, so the tray captures show the app as it
# usually runs, with no taskbar button. On a slow guest the window can appear after the
# waits above, so wait up to 20 s for it to appear before closing it.
for ($i = 0; $i -lt 20 -and -not (Get-DetailsWindow); $i++) {
    Start-Sleep -Seconds 1
}
for ($i = 0; $i -lt 5 -and ($open = Get-DetailsWindow); $i++) {
    $open.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Start-Sleep -Seconds 2
}
Note "details window open before the tray captures: $([bool](Get-DetailsWindow))"

# ---- 00 tray list ------------------------------------------------------------------------------------
$f = Open-Flyout
Clear-Focus $f 20 18
Park-Pointer
Start-Sleep -Seconds 62   # a full minute of graphs; the window opened next keeps it
Save-LocaleCapture '00-tray-dark' $f

# ---- 01 Overview -------------------------------------------------------------------------------------
$detailsButton = Find-ById $f 'DetailsButton' 'Button'
if (-not $detailsButton) { throw 'no DetailsButton: the installed build predates the automation IDs' }
Invoke-Click $detailsButton
$w = $null
for ($i = 0; $i -lt 20 -and -not $w; $i++) {
    Start-Sleep -Seconds 1
    $w = Get-DetailsWindow
}
if (-not $w) { throw 'no details window' }

# Click empty wallpaper so the flyout closes, as it does when the user clicks away.
[UiNative]::SetCursorPos((P 120), (P 120)) | Out-Null
Start-Sleep -Milliseconds 200
[UiNative]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
[UiNative]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Seconds 1
Note "flyout open before the overview capture: $([bool](Get-Flyout))"
Start-Sleep -Seconds 2

Set-WindowCentered $w (P 1100) (P 700)
Start-Sleep -Seconds 1
Clear-Focus $w 700 80   # right of the page title
Park-Pointer
Save-LocaleCapture '01-overview-dark' $w

# ---- 02 a server's page ------------------------------------------------------------------------------
$item = Find-ById $w 'ServerNavItem_database'
if (-not $item) { throw 'no database navigation item' }
Invoke-Click $item
Start-Sleep -Seconds 2
Clear-Focus $w 700 80
Park-Pointer
Save-LocaleCapture '02-server-dark' $w

# ---- 04 Docker, on a server's page -------------------------------------------------------------------
<# Scroll the page so that an element's top is at a logical height below the window's top. #>
function Set-PageScroll($Element, [double]$FromTop) {
    $canScroll = New-Object System.Windows.Automation.PropertyCondition($UiA::IsScrollPatternAvailableProperty, $true)
    $page = $w.FindAll('Descendants', $canScroll) |
        Where-Object {
            $_.Current.BoundingRectangle.Width -gt (P 500) -and
            $_.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).Current.VerticallyScrollable
        } |
        Select-Object -First 1
    if (-not $page) { throw 'the page does not scroll' }
    $scroll = $page.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)

    # An element that is scrolled out of view has no position, so look for it down the page first.
    for ($at = 0; $at -le 100 -and $Element.Current.BoundingRectangle.IsEmpty; $at += 10) {
        $scroll.SetScrollPercent(-1, $at)
        Start-Sleep -Milliseconds 300
    }
    if ($Element.Current.BoundingRectangle.IsEmpty) { throw 'the element never came into view' }

    # VerticalViewSize is the visible share of the content, in percent; the scroll position is a share of the rest.
    $visible = $page.Current.BoundingRectangle.Height
    $hidden = $visible * 100 / $scroll.Current.VerticalViewSize - $visible
    $distance = $Element.Current.BoundingRectangle.Y - $w.Current.BoundingRectangle.Y - (P $FromTop)
    $percent = $scroll.Current.VerticalScrollPercent + $distance * 100 / $hidden
    $scroll.SetScrollPercent(-1, [Math]::Max([double]0, [Math]::Min([double]100, $percent)))
    Start-Sleep -Seconds 1
}

$item = Find-ById $w 'ServerNavItem_web'
if (-not $item) { throw 'no web navigation item' }
Invoke-Click $item
Start-Sleep -Seconds 2
$stack = Find-ById $w 'Stack_shop'
if (-not $stack) { throw 'no shop stack' }
$stack.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
Start-Sleep -Seconds 1
Set-PageScroll (Find-ById $w 'StackSearchBox') 110
Park-Pointer
Save-LocaleCapture '04-docker-dark' $w

# ---- 03 adding a server ------------------------------------------------------------------------------
<# Fill a text box in the dialog. #>
function Set-Box([string]$AutomationId, [string]$Text) {
    $box = Find-ById $w $AutomationId
    if (-not $box) { throw "no $AutomationId" }
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}
Invoke-Click (Find-ById $w 'AddServerNavItem')
Start-Sleep -Seconds 2
Invoke-Click (Find-ById $w 'PrimaryButton')   # New server: staging is left to pick, so the dialog starts there
Start-Sleep -Seconds 1
Set-Box 'ServerDisplayNameBox' 'Mail server'
Set-Box 'ServerNameBox' 'mail'
Set-Box 'ServerAddressBox' 'mail.example.com'
Set-Box 'ServerUserBox' 'deploy'
Set-Box 'ServerPortBox' '2222'
Set-Box 'ServerKeyBox' '~/.ssh/id_ed25519'
Park-Pointer
Save-LocaleCapture '03-editor-dark' $w

$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
Note 'done'
