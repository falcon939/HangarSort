$ScriptDir = $PSScriptRoot
$DesktopPath = [Environment]::GetFolderPath('Desktop')
$ShortcutPath = Join-Path -Path $DesktopPath -ChildPath "HangarSort.lnk"
$WshShell = New-Object -ComObject WScript.Shell
$Shortcut = $WshShell.CreateShortcut($ShortcutPath)
$Shortcut.TargetPath = Join-Path -Path $ScriptDir -ChildPath "launch_silent.vbs"
$Shortcut.WorkingDirectory = $ScriptDir
$Shortcut.IconLocation = Join-Path -Path $ScriptDir -ChildPath "MsfsModOrganizer\Assets\icon.ico"
$Shortcut.Description = "Launch HangarSort"
$Shortcut.Save()
Write-Host "Desktop shortcut created: $ShortcutPath"
