# Non-mutating WinForms smoke test against the exact candidate.
# Run in a Windows desktop test session. No real settings are written.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Executable)
$ErrorActionPreference = 'Stop'
if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    throw 'Run this test in an STA Windows PowerShell session.'
}
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$exe = (Resolve-Path -LiteralPath $Executable).Path
$assembly = [Reflection.Assembly]::LoadFile($exe)
$flags = [Reflection.BindingFlags]'Instance,Public,NonPublic'
$journalType = $assembly.GetType('FrameShift.Journal', $true)
$formType = $assembly.GetType('FrameShift.MainForm', $true)
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('FrameShift-UI-test-' + [Guid]::NewGuid().ToString('N'))
$j = $null
$form = $null
try {
    $j = $journalType.GetConstructor($flags,$null,[Type[]]@([string]),$null).Invoke([object[]]@([string]$fixture))
    $form = $formType.GetConstructor($flags,$null,[Type[]]@($journalType),$null).Invoke([object[]]@($j.PSObject.BaseObject))
    $form.CreateControl()
    foreach ($size in @(@(960,780),@(580,540))) {
        $form.Size = New-Object Drawing.Size($size[0],$size[1])
        $form.PerformLayout()
        $root = $form.Controls[0]
        $root.PerformLayout()
        $toolbar = @($root.Controls | Where-Object { $_ -is [Windows.Forms.FlowLayoutPanel] })[0]
        $toolbar.PerformLayout()
        if ($toolbar.Controls.Count -ne 4) { throw 'Missing toolbar actions.' }
        foreach ($button in $toolbar.Controls) {
            if ($button.Right -gt $toolbar.ClientSize.Width -or $button.Bottom -gt $toolbar.ClientSize.Height) {
                throw "Toolbar clips '$($button.Text)' at $($size[0])x$($size[1])."
            }
        }
        Write-Output "PASS: four toolbar actions fit $($size[0])x$($size[1])"
    }
    # Read-only scan; no real selection, no confirmation or settings writes.
    $formType.GetMethod('Scan',$flags).Invoke($form.PSObject.BaseObject,[object[]]@()) | Out-Null
    $choices = $formType.GetField('choices',$flags).GetValue($form.PSObject.BaseObject)
    if ($choices.CheckedItems.Count -ne 0) { throw 'Scan preselected settings.' }
    $formType.GetMethod('Apply',$flags).Invoke($form.PSObject.BaseObject,[object[]]@()) | Out-Null
    $formType.GetMethod('Revert',$flags).Invoke($form.PSObject.BaseObject,[object[]]@()) | Out-Null
    $log = $formType.GetField('log',$flags).GetValue($form.PSObject.BaseObject)
    if ($log.Text -notmatch 'Select at least one available setting' -or $log.Text -notmatch 'No saved changes') {
        throw 'Missing no-op feedback.'
    }
    $data = $journalType.GetField('Data',$flags).GetValue($j.PSObject.BaseObject)
    if ($data.Changes.Count -ne 0 -or (Test-Path -LiteralPath (Join-Path $fixture 'rollback.xml'))) {
        throw 'No-op test unexpectedly wrote recovery data.'
    }
    Write-Output 'PASS: read-only scan, no preselected settings, empty Apply and Revert safely do nothing.'
} finally {
    if ($null -ne $form) { $form.Dispose() }
    if ($null -ne $j) { $j.Dispose() }
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}
