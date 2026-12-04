Set shell = CreateObject("WScript.Shell")
psScript = shell.ExpandEnvironmentStrings("%USERPROFILE%\.config\noctalia\start-rice.ps1")
shell.Run "powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File """ & psScript & """", 0, False
