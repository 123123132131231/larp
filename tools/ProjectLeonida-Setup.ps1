$ErrorActionPreference="Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$Repo="https://github.com/123123132131231/larp.git";$Branch="project-leonida/dev";$Commit="7439d818a065c047bc167374def9cbfac9685ce7";$Target="x86_64-pc-windows-msvc"
$Work=Join-Path $env:LOCALAPPDATA "ProjectLeonida-Setup\source"
$f=New-Object Windows.Forms.Form;$f.Text="Project Leonida Setup";$f.Size=New-Object Drawing.Size(720,520);$f.StartPosition="CenterScreen";$f.BackColor=[Drawing.Color]::FromArgb(20,25,34);$f.ForeColor=[Drawing.Color]::White;$f.Font=New-Object Drawing.Font("Segoe UI",9)
function label($t,$x,$y,$w,$h,$s=10){$c=New-Object Windows.Forms.Label;$c.Text=$t;$c.Location=New-Object Drawing.Point($x,$y);$c.Size=New-Object Drawing.Size($w,$h);$c.ForeColor=[Drawing.Color]::White;$c.Font=New-Object Drawing.Font("Segoe UI",$s);$f.Controls.Add($c);return $c}
function btn($t,$x,$y,$w,$h){$c=New-Object Windows.Forms.Button;$c.Text=$t;$c.Location=New-Object Drawing.Point($x,$y);$c.Size=New-Object Drawing.Size($w,$h);$c.FlatStyle="Flat";$c.BackColor=[Drawing.Color]::FromArgb(42,61,85);$c.ForeColor=[Drawing.Color]::White;$f.Controls.Add($c);return $c}
label "PROJECT LEONIDA" 24 18 500 34 19|Out-Null;label "Windows build and install assistant" 26 54 500 25 10|Out-Null
label "Choose the existing LARP runtime folder containing bin\larp.exe." 26 100 660 30 10|Out-Null
$p=New-Object Windows.Forms.TextBox;$p.Location=New-Object Drawing.Point(26,135);$p.Size=New-Object Drawing.Size(540,26);$f.Controls.Add($p)
$b=btn "Browse..." 580 133 105 30
label "Requires Git, Rust 1.98.1, Visual Studio C++ Build Tools and Windows SDK." 26 178 660 35 9|Out-Null
$go=btn "Build & Install" 26 222 150 40;$src=btn "Open source" 190 222 130 40;$st=label "Ready. No files changed yet." 26 275 660 25 10
$log=New-Object Windows.Forms.TextBox;$log.Location=New-Object Drawing.Point(26,310);$log.Size=New-Object Drawing.Size(660,150);$log.Multiline=$true;$log.ReadOnly=$true;$log.ScrollBars="Vertical";$log.BackColor=[Drawing.Color]::FromArgb(8,12,18);$log.ForeColor=[Drawing.Color]::LightGreen;$f.Controls.Add($log)
function say($x){$log.AppendText([string]$x+[Environment]::NewLine);[Windows.Forms.Application]::DoEvents()}
$b.Add_Click({$d=New-Object Windows.Forms.FolderBrowserDialog;$d.Description="Select the LARP runtime root";if($d.ShowDialog() -eq "OK"){$p.Text=$d.SelectedPath}})
$src.Add_Click({Start-Process "https://github.com/123123132131231/larp/tree/project-leonida/dev"})
$go.Add_Click({
 $go.Enabled=$false
 try {
  $dest=Join-Path $p.Text "bin\larp.exe"
  if(-not $p.Text -or -not (Test-Path $dest)){throw "Select the runtime root containing bin\larp.exe."}
  if(-not (Get-Command git -ErrorAction SilentlyContinue)){throw "Git for Windows is required."}
  if(-not (Get-Command cargo -ErrorAction SilentlyContinue)){throw "Rust is required. Install rustup, then reopen this app."}
  if(Test-Path $Work){Remove-Item $Work -Recurse -Force}
  New-Item -ItemType Directory -Force -Path (Split-Path $Work)|Out-Null
  say "Cloning source..."
  git clone --filter=blob:none --branch $Branch --single-branch $Repo $Work 2>&1|%{say "$_"}
  if($LASTEXITCODE -ne 0){throw "Git clone failed."}
  git -C $Work checkout $Commit 2>&1|%{say "$_"}
  if($LASTEXITCODE -ne 0){throw "Could not check out pinned revision."}
  say "Building release executable..."
  Push-Location $Work
  try {cargo build --release -p larp --target $Target 2>&1|%{say "$_"};if($LASTEXITCODE -ne 0){throw "Build failed. Check MSVC C++ Build Tools and Windows SDK."}} finally {Pop-Location}
  $built=Join-Path $Work "target\$Target\release\larp.exe"
  if(-not (Test-Path $built)){throw "Built executable not found."}
  $backup="$dest.backup-$(Get-Date -Format yyyyMMdd-HHmmss)";Copy-Item $dest $backup;Copy-Item $built $dest -Force
  say "Installed. Backup: $backup";$st.Text="Install complete."
  [Windows.Forms.MessageBox]::Show("Installed. Backup: $backup. Profile is experimental; performance is not guaranteed.","Project Leonida","OK","Information")|Out-Null
 } catch {say "ERROR: $($_.Exception.Message)";$st.Text="Setup stopped. See log."}
 finally {$go.Enabled=$true}
})
[void]$f.ShowDialog()
