# Starts s&box straight into a cutscene: .\Play.ps1 intro
# or on a game's whole map, gtaiv or rdr1: .\Play.ps1 -Map rdr1. Add -As rdr1 to be that game's lead there.
# With both, the scene plays on the map, right where it happens: .\Play.ps1 intro -Map gtaiv
# "Play Cutscene.cmd" and "Play Map.cmd" do the same, and ask which when double-clicked. Needs version 25 or newer installed first.
param( [Parameter( Position = 0 )] [string] $Scene, [string] $Sbox, [string] $Map, [string] $As )
$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$places = @( $Sbox, (Join-Path (Split-Path -Parent (Split-Path -Parent $Here)) "sbox-public"), (Join-Path $HOME "Documents\Codex\sbox-public") ) | Where-Object { $_ }
$Sbox = $places | Where-Object { Test-Path -LiteralPath (Join-Path $_ "game\sbox.exe") } | Select-Object -First 1

function Stop-With( $Message ) { Write-Host "`n$Message" -ForegroundColor Red; exit 1 }

if ( -not $Sbox ) { Stop-With "Can't find sbox.exe. Run this again with -Sbox followed by the full path of sbox-public in quotes." }

# Older versions lose most of their textures partway through
$mount = Join-Path $Sbox "game\mounts\RAGE\package.local.rage.dll"
$installed = 0
if ( Test-Path -LiteralPath $mount ) {
	$text = [System.Text.Encoding]::GetEncoding( 28591 ).GetString( [System.IO.File]::ReadAllBytes( $mount ) ).Replace( "$([char] 0)", "" )
	if ( $text -match "v(\d+) mounted in" ) { $installed = [int] $Matches[1] }
}
if ( $installed -lt 25 ) { Stop-With "The version in s&box is older than 25, so it can't do this properly yet. Run Install RAGE first." }

if ( $Map ) {
	# Whatever they'd call it
	$Map = switch -Regex ( $Map.Trim() ) { "^(1|gta|gtaiv|gta iv|gta4|liberty.*)$" { "gtaiv" } "^(2|rdr|rdr1|red dead.*|new austin)$" { "rdr1" } default { "" } }
	if ( -not $Map ) { Stop-With "Choose 1 for GTA IV or 2 for RDR1." }
	$scenes = @{ gtaiv = "mount://gtaiv/maps/liberty_city.scene"; rdr1 = "mount://rdr1/maps/new_austin.scene" }
	if ( Get-Process -Name "sbox", "sbox-dev" -ErrorAction SilentlyContinue ) { Stop-With "s&box is already open. Close it first, or start a new Sandbox game and pick the map there." }
	Write-Host "Starting s&box on the map. The first time takes a few minutes, as it learns where everything is."
	$options = "+game facepunch.sandbox $($scenes[$Map])"
	if ( $Scene ) {
		if ( $Scene.Trim() -notmatch "^[\w./-]+$" ) { Stop-With "'$Scene' doesn't look like a cutscene name." }
		# Both games have some by the same name, and only the map's own can play on it
		$options += " +rage.cutscene $Map/$($Scene.Trim() -replace '^.*/', '')"
	}
	if ( $As ) { $options += " +rage.controller $As" }
	Start-Process -FilePath (Join-Path $Sbox "game\sbox.exe") -WorkingDirectory (Join-Path $Sbox "game") -ArgumentList $options
	exit 0
}

if ( -not $Scene ) { $Scene = Read-Host "Cutscene to play (like intro, or rdr1/intro_01)" }
$Scene = $Scene.Trim()
if ( $Scene -notmatch "^[\w./-]+$" ) { Stop-With "'$Scene' doesn't look like a cutscene name." }
if ( Get-Process -Name "sbox", "sbox-dev" -ErrorAction SilentlyContinue ) { Stop-With "s&box is already open. Type this in its console instead:  rage.cutscene $Scene" }

Write-Host "Starting s&box with '$Scene'. The map loads first, so give it a minute or two."
$options = "+game facepunch.sandbox +rage.cutscene $Scene"
Start-Process -FilePath (Join-Path $Sbox "game\sbox.exe") -WorkingDirectory (Join-Path $Sbox "game") -ArgumentList $options
exit 0
