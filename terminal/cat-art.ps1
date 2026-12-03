# Cute frosted-terminal braille art inspired by the Niri + Noctalia screenshot
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Clear-Host

$art = @"

               ⢀⣀⣀⡀                       ⢀⣀⣀⡀
            ⢀⣴⣿⣿⣿⣷⣦⣄⡀             ⢀⣠⣴⣾⣿⣿⣿⣦⡀
           ⢀⣾⣿⣿⣿⣿⣿⣿⣿⣷⣦⣤⣀⣀⣀⣤⣴⣾⣿⣿⣿⣿⣿⣿⣿⣷⡀
           ⢸⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⣿⡇
           ⢸⣿⣿⡿⠋⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⠙⢿⣿⣿⡇
           ⢸⣿⡟⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⢻⣿⡇
          ⢀⣾⡟⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢻⣷⡀
         ⢀⣾⡟⠀⠀⠀⠀⠀⢀⣀⡀⠀⠀⠀⠀⠀⠀⠀⠀⢀⣀⡀⠀⠀⠀⠀⠀⢻⣷⡀
         ⢸⣿⠁⠀⠀⠀⠀⢠⣿⣿⣿⡄⠀⠀⠀⠀⠀⠀⢠⣿⣿⣿⡄⠀⠀⠀⠀⠈⣿⡇
         ⢸⣿⠀⠀⠀⠀⠀⠈⠻⠿⠟⠁⠀⠀⢀⣀⠀⠀⠈⠻⠿⠟⠁⠀⠀⠀⠀⠀⣿⡇
         ⢸⣿⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠈⠛⠛⠁⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⣿⡇
         ⠈⢿⣧⠀⠀⠀⠀⠀⠀⠀⠀⠀ ╰───╯ ⠀⠀⠀⠀⠀⠀⠀⠀⠀⣼⡿⠁
          ⠈⠻⣷⣤⡀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⠀⢀⣤⣾⠟⠁
             ⠈⠙⠻⢿⣶⣤⣤⣀⣀⣀⠀⠀⠀⠀⣀⣀⣀⣤⣤⣶⡿⠟⠋⠁
                     ⠉⠉⠙⠛⠛⠛⠛⠛⠛⠛⠛⠋⠉⠉

"@

Write-Host $art -ForegroundColor Gray
Write-Host ("        " + $env:USERNAME + "@" + $env:COMPUTERNAME.ToLower() + "  •  Noctalia-Win") -ForegroundColor DarkMagenta
Write-Host ""
