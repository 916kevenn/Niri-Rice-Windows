Set fso = CreateObject("Scripting.FileSystemObject")
Set shell = CreateObject("WScript.Shell")
scriptDir = fso.GetParentFolderName(WScript.ScriptFullName)
exePath = scriptDir & "\NoctaliaPanel.exe"
If fso.FileExists(exePath) Then
    shell.Run Chr(34) & exePath & Chr(34), 0, False
End If
