Set WshShell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
scriptPath = WScript.ScriptFullName
scriptDir = fso.GetParentFolderName(scriptPath)

WshShell.CurrentDirectory = scriptDir
WshShell.Run """" & scriptDir & "\launch.bat""", 0, False
