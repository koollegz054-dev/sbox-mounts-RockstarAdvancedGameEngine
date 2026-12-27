# Adds the RAGE page to the Q menu, builds the mount, and starts s&box. Close s&box before running it.
# "Install RAGE.cmd" runs this with -Map gtaiv -As gtaiv when double-clicked.
# -Map opens Sandbox on that game's map, gtaiv or rdr1. -As plays as that game's lead. -Play opens it in a cutscene instead, such as rdr1/marston_death_seq.
# -Samples also copies a few files of each game into game\logs\rage-samples-gtaiv.zip and rage-samples-rdr1.zip (GTA IV's
# opening scene, and Red Dead Redemption's sounds, ground and characters), so they can be checked. The games aren't changed.
param(
	[string] $Sbox, [switch] $NoStart, [switch] $Samples, [string] $Play, [ValidateSet( "", "gtaiv", "rdr1" )] [string] $As, [ValidateSet( "", "gtaiv", "rdr1" )] [string] $Map,
	[string] $GtaIv = "C:\Program Files (x86)\Steam\steamapps\common\Grand Theft Auto IV",
	[string] $Rdr1 = "C:\Program Files (x86)\Steam\steamapps\common\Red Dead Redemption"
)
$ErrorActionPreference = "Stop"
$Version = 25
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
if ( -not $Sbox ) {
	# Beside the folder this one is in, or where it usually is when this was unzipped somewhere else
	$places = @( (Join-Path (Split-Path -Parent (Split-Path -Parent $Here)) "sbox-public"), (Join-Path $HOME "Documents\Codex\sbox-public") )
	$Sbox = $places | Where-Object { Test-Path -LiteralPath (Join-Path $_ "game\addons\sandbox\Code") } | Select-Object -First 1
	if ( -not $Sbox ) { $Sbox = $places[0] }
}
$Logging = $false

function Stop-With( $Message ) {
	Write-Host "`n$Message" -ForegroundColor Red
	Write-Host "Version $Version is NOT installed." -ForegroundColor Red
	if ( $script:Logging ) { Stop-Transcript | Out-Null }
	exit 1
}

Write-Host "Installing RAGE mounts, version $Version" -ForegroundColor Cyan
# The build names the mount after this folder, so another name would leave the old one running beside it
if ( (Split-Path -Leaf $Here) -ne "RAGE" ) { Stop-With "This folder is called $(Split-Path -Leaf $Here). Rename it to RAGE, in place of the old one, and run this again." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\addons\sandbox\Code")) ) { Stop-With "Can't find sbox-public at $Sbox. Run this again with -Sbox followed by its full path in quotes." }
if ( Get-Process -Name "sbox", "sbox-dev" -ErrorAction SilentlyContinue ) { Stop-With "s&box is still running. Close it and run this again." }

# Everything shown here is also kept in game\logs\rage-install.log
$Logs = Join-Path $Sbox "game\logs"
New-Item -ItemType Directory -Path $Logs -Force | Out-Null
try { Start-Transcript -LiteralPath (Join-Path $Logs "rage-install.log") -Force | Out-Null; $Logging = $true } catch { Write-Host "Carrying on without a log." }

function Invoke-Step( $Name, $StepArguments ) {
	Write-Host "`n== $Name" -ForegroundColor Cyan
	$all = @( "run", "--project", "engine/Tools/SboxBuild/SboxBuild.csproj", "--" ) + $StepArguments
	# Through Out-Host so the log gets it too
	& dotnet $all | Out-Host
	if ( $LASTEXITCODE -ne 0 ) { Stop-With "$Name failed. The reason is above, and in game\logs\rage-install.log." }
}

Set-Location -LiteralPath $Sbox
Write-Host "`n== Adding the RAGE page to the Q menu" -ForegroundColor Cyan
Copy-Item -LiteralPath (Join-Path $Here "Gamemode\addons\sandbox") -Destination (Join-Path $Sbox "game\addons") -Recurse -Force
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\addons\sandbox\Code\UI\SpawnMenu\RagePage.cs")) ) { Stop-With "The page wasn't copied." }

Invoke-Step "Building the mount" @( "build-mount", "--project", (Join-Path $Here ".sbproj") )
Invoke-Step "Building the menus" @( "build-addons", "--seed-only" )

# The game only sees what was rebuilt, so look inside both for something only this version has
function Test-Contains( $Path, $Text ) {
	$full = Join-Path $Sbox $Path
	if ( -not (Test-Path -LiteralPath $full) ) { return $false }
	return [System.Text.Encoding]::GetEncoding( 28591 ).GetString( [System.IO.File]::ReadAllBytes( $full ) ).Contains( $Text )
}
function Get-Mark( $Text ) { return -join ( $Text.ToCharArray() | ForEach-Object { "$_" + [char] 0 } ) }
$Mark = Get-Mark "v$Version mounted in"
if ( -not (Test-Contains "game\mounts\RAGE\package.local.rage.dll" $Mark) ) { Stop-With "The mount wasn't rebuilt, so s&box would still run the old version." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage.shader_c")) ) { Stop-With "The mount's shader wasn't built, so models would have no textures." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage_ground.shader_c")) ) { Stop-With "The mount's ground shader wasn't built, so Red Dead's ground would be missing." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage_sky.shader_c")) ) { Stop-With "The mount's sky shader wasn't built, so the maps would have no sky." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage_lens.shader_c")) ) { Stop-With "The mount's lens shader wasn't built, so the maps would be too dark." }
if ( -not (Test-Contains "game\addons\sandbox\.bin\package.facepunch.sandbox.dll" (Get-Mark "RAGE mounts, version $Version")) ) { Stop-With "The Q menu wasn't rebuilt, so it wouldn't have the RAGE page." }

if ( $Samples ) {
	Write-Host "`n== Copying samples for checking" -ForegroundColor Cyan
	& dotnet run -c Release --project (Join-Path $Here "tests\RageChecks.csproj") -- samples $GtaIv $Rdr1 $Logs | Out-Host
	# Nothing else depends on this, so carry on either way
	if ( $LASTEXITCODE -ne 0 ) { Write-Host "The samples weren't copied. Everything else is installed." -ForegroundColor Yellow }
}

Write-Host "`nVersion $Version is installed." -ForegroundColor Green
if ( $Logging ) { Stop-Transcript | Out-Null }
if ( $Play -and -not $NoStart ) { & (Join-Path $Here "Play.ps1") $Play -Sbox $Sbox; exit $LASTEXITCODE }
if ( $Map -and -not $NoStart ) { & (Join-Path $Here "Play.ps1") -Map $Map -As $As -Sbox $Sbox; exit $LASTEXITCODE }
if ( $As -and -not $NoStart ) {
	Write-Host "Starting Sandbox as the lead of $As. The map loads first, so give it a minute or two."
	Start-Process -FilePath (Join-Path $Sbox "game\sbox.exe") -WorkingDirectory (Join-Path $Sbox "game") -ArgumentList "+game facepunch.sandbox +rage.controller $As"
	exit 0
}
if ( -not $NoStart ) { Start-Process -FilePath (Join-Path $Sbox "game\sbox.exe") -WorkingDirectory (Join-Path $Sbox "game") }
