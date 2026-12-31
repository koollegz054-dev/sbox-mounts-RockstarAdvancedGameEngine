# Starts s&box straight into a cutscene: .\Play.ps1 intro
# or on a game's whole map, gtaiv, rdr1, gtav, rdr2, guarma, prologue or hatchet, the last two being GTA V's North Yankton: .\Play.ps1 -Map rdr1. Add -As rdr1 to be that game's lead there.
# With both, the scene plays on the map, right where it happens: .\Play.ps1 intro -Map gtaiv
# "Play Cutscene.cmd" and "Play Map.cmd" do the same, and ask which when double-clicked. Needs version 25 or newer installed first.
# -Menu only opens s&box, for picking a game and a map there, which "Open sbox.cmd" does. -Flat opens Sandbox on Flatgrass, and with -As rdr2 or another game's name as its lead.
param( [Parameter( Position = 0 )] [string] $Scene, [string] $Sbox, [string] $Map, [string] $As, [switch] $Menu, [switch] $Flat )
$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$places = @( $Sbox, (Join-Path (Split-Path -Parent (Split-Path -Parent $Here)) "sbox-public"), (Join-Path $HOME "Documents\Codex\sbox-public") ) | Where-Object { $_ }
$Sbox = $places | Where-Object { Test-Path -LiteralPath (Join-Path $_ "game\sbox.exe") } | Select-Object -First 1

function Stop-With( $Message ) { Write-Host "`n$Message" -ForegroundColor Red; exit 1 }

# Now and then s&box trips over itself while it starts and leaves a mount out, and then none of these games are there.
# It only says so in its log, so this waits until they're in and speaks up if they aren't going to be.
function Start-Sbox( $Options ) {
	$start = @{ FilePath = (Join-Path $Sbox "game\sbox.exe"); WorkingDirectory = (Join-Path $Sbox "game") }
	if ( $Options ) { $start.ArgumentList = $Options }
	$since = Get-Date
	Start-Process @start
	$log = Join-Path $Sbox "game\logs\sbox.log"
	for ( $i = 0; $i -lt 40; $i++ ) {
		Start-Sleep -Seconds 3
		try {
			if ( -not (Test-Path -LiteralPath $log) -or (Get-Item -LiteralPath $log).LastWriteTime -lt $since ) { continue }
			$file = [System.IO.File]::Open( $log, "Open", "Read", "ReadWrite, Delete" )
			try { $text = (New-Object System.IO.StreamReader( $file )).ReadToEnd() } finally { $file.Dispose() }
		} catch { continue }
		if ( $text -match "types of mount assembly package\.local\.rage" ) { Stop-With "s&box left the games out this time, which it does now and then while it starts. Close it and run this again." }
		if ( $text -match "v\d+ mounted in" ) { break }
	}
	exit 0
}

# On a PC with little memory, what s&box keeps of its own textures has to leave a map some room
$Room = ""
try { if ( (Get-CimInstance -ClassName Win32_ComputerSystem).TotalPhysicalMemory -lt 11GB ) { $Room = "-borealisvulkan-texturebudget 600 " } } catch { }

if ( -not $Sbox ) { Stop-With "Can't find sbox.exe. Run this again with -Sbox followed by the full path of sbox-public in quotes." }

if ( $Menu -or $Flat ) {
	if ( Get-Process -Name "sbox", "sbox-dev" -ErrorAction SilentlyContinue ) { Stop-With "s&box is already open." }
	# Without a map Sandbox opens its own, which is Flatgrass
	$options = if ( $Flat ) { "$($Room)+game facepunch.sandbox$(if ( $As ) { " +rage.controller $As" })" } else { $Room.Trim() }
	Write-Host $(if ( $Flat ) { "Starting Sandbox on Flatgrass. It can take a minute or two." } else { "Starting s&box. Pick a game and a map there." })
	Start-Sbox $options
}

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
	$Map = switch -Regex ( $Map.Trim() ) { "^(1|gta|gtaiv|gta iv|gta4|liberty.*)$" { "gtaiv" } "^(6|rdr2|red dead.*2|the five states|five states)$" { "rdr2" } "^(7|guarma)$" { "guarma" } "^(2|rdr|rdr1|red dead|red dead redemption|new austin)$" { "rdr1" } "^(3|v|gta5|gtav|gta v|gta 5|los santos|san andreas)$" { "gtav" } "^(4|prologue|north yankton|ludendorff)$" { "prologue" } "^(5|hatchet|bury the hatchet)$" { "hatchet" } default { "" } }
	if ( -not $Map ) { Stop-With "Choose 1 for GTA IV, 2 for RDR1, 3 for GTA V, 4 or 5 for North Yankton, 6 for RDR2 or 7 for Guarma." }
	$scenes = @{ gtaiv = "mount://gtaiv/maps/liberty_city.scene"; rdr1 = "mount://rdr1/maps/new_austin.scene"; gtav = "mount://gtav/maps/los_santos.scene"
		prologue = "mount://gtav/maps/north_yankton_prologue.scene"; hatchet = "mount://gtav/maps/north_yankton_bury_the_hatchet.scene"
		rdr2 = "mount://rdr2/maps/five_states.scene"; guarma = "mount://rdr2/maps/guarma.scene" }
	if ( Get-Process -Name "sbox", "sbox-dev" -ErrorAction SilentlyContinue ) { Stop-With "s&box is already open. Close it first, or start a new Sandbox game and pick the map there." }
	if ( $Map -eq "gtav" -and $installed -lt 36 -or $Map -in "prologue", "hatchet" -and $installed -lt 37 -or $Map -in "rdr2", "guarma" -and $installed -lt 40 ) { Stop-With "The version in s&box is too old to have that map. Run Install RAGE first." }
	Write-Host "Starting s&box on the map. The first time takes a few minutes, as it learns where everything is."
	$options = "$Room+game facepunch.sandbox $($scenes[$Map])"
	if ( $Scene ) {
		if ( $Scene.Trim() -notmatch "^[\w./-]+$" ) { Stop-With "'$Scene' doesn't look like a cutscene name." }
		# Both games have some by the same name, and only the map's own can play on it
		$game = if ( $Map -in "prologue", "hatchet" ) { "gtav" } elseif ( $Map -eq "guarma" ) { "rdr2" } else { $Map }
		$options += " +rage.cutscene $game/$($Scene.Trim() -replace '^.*/', '')"
	}
	if ( $As ) { $options += " +rage.controller $As" }
	Start-Sbox $options
}

if ( -not $Scene ) { $Scene = Read-Host "Cutscene to play (like intro, or rdr1/intro_01)" }
$Scene = $Scene.Trim()
if ( $Scene -notmatch "^[\w./-]+$" ) { Stop-With "'$Scene' doesn't look like a cutscene name." }
if ( Get-Process -Name "sbox", "sbox-dev" -ErrorAction SilentlyContinue ) { Stop-With "s&box is already open. Type this in its console instead:  rage.cutscene $Scene" }

Write-Host "Starting s&box with '$Scene'. The map loads first, so give it a minute or two."
$options = "$Room+game facepunch.sandbox +rage.cutscene $Scene"
Start-Sbox $options
