# Adds the RAGE page to the Q menu, builds the mount, and starts s&box. Close s&box before running it.
# "Install RAGE.cmd" runs this with -Map gtav -As gtav when double-clicked, which is gtaiv for whoever doesn't have GTA V.
# -Map opens Sandbox on that game's map, gtaiv, rdr1 or gtav. -As plays as a game's lead, gtaiv, rdr1 or gtav. -Play opens it in a cutscene instead, such as rdr1/marston_death_seq.
# -Samples also copies a few files of each game into game\logs\rage-samples-gtaiv.zip and rage-samples-rdr1.zip (GTA IV's
# opening scene, and Red Dead Redemption's sounds, ground and characters), so they can be checked. The games aren't changed.
param(
	[string] $Sbox, [switch] $NoStart, [switch] $Samples, [string] $Play, [ValidateSet( "", "gtaiv", "rdr1", "gtav" )] [string] $As, [ValidateSet( "", "gtaiv", "rdr1", "gtav" )] [string] $Map,
	[string] $GtaIv = "C:\Program Files (x86)\Steam\steamapps\common\Grand Theft Auto IV",
	[string] $Rdr1 = "C:\Program Files (x86)\Steam\steamapps\common\Red Dead Redemption",
	[string] $GtaV
)
$ErrorActionPreference = "Stop"
$Version = 36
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

# ---- GTA V

# Its archives are locked with two things: a key inside the game's own program, and tables that haven't been in there for years.
# CodeWalker, which everybody uses to open this game, has those in a file that's useless without the first. It's got from
# CodeWalker's own page, at a version that can't change, and only used if it's exactly the file that's expected. A copy beside
# this script is used instead, for a PC that isn't online.
$TablesFrom = "https://raw.githubusercontent.com/dexyfex/CodeWalker/485d56bec00262ed7fa472261cce7bbc6202b96e/CodeWalker.Core/Resources/magic.dat"
$TablesAre = "DC35981F822E892CED3AA81D31E7A96927D573EE28F67417592B5AFEAF330832"

function Find-GtaV {
	if ( $GtaV ) { return $GtaV }
	$steam = "C:\Program Files (x86)\Steam"
	try { $steam = (Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -ErrorAction Stop).SteamPath.Replace( "/", "\" ) } catch { }
	$places = @( $steam )
	# A drive that isn't there any more is no reason to stop, which it would be for Join-Path
	$list = "$steam\steamapps\libraryfolders.vdf"
	if ( Test-Path -LiteralPath $list ) { foreach ( $found in [regex]::Matches( [System.IO.File]::ReadAllText( $list ), '"path"\s+"([^"]+)"' ) ) { $places += $found.Groups[1].Value.Replace( "\\", "\" ) } }
	foreach ( $place in $places ) {
		$folder = "$place\steamapps\common\Grand Theft Auto V Enhanced"
		if ( Test-Path -LiteralPath $folder ) { return $folder }
	}
	return $null
}

$HasGtaV = $false
$folder = Find-GtaV
$locked = Join-Path $Here "Code\GtaV\Rpf7Locked.cs"
if ( $folder -and (Test-Path -LiteralPath $locked) ) {
	Write-Host "`n== Getting ready for GTA V" -ForegroundColor Cyan
	$code = [System.IO.File]::ReadAllText( $locked )
	if ( $code -notmatch 'Data = ""' ) { $HasGtaV = $true; Write-Host "That was done before." }
	else {
		$tables = Join-Path $Here "magic.dat"
		$fetched = $null
		try {
			if ( -not (Test-Path -LiteralPath $tables) ) {
				$fetched = Join-Path ([System.IO.Path]::GetTempPath()) "rage-magic-$PID.dat"
				$tables = $fetched
				Write-Host "Downloading CodeWalker's magic.dat (150 KB) from github.com/dexyfex/CodeWalker."
				[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
				$ProgressPreference = "SilentlyContinue"
				Invoke-WebRequest -UseBasicParsing -Uri $TablesFrom -OutFile $tables
			}
			if ( (Get-FileHash -LiteralPath $tables -Algorithm SHA256).Hash -ne $TablesAre ) { throw "it isn't the file that was expected" }
			$text = [Convert]::ToBase64String( [System.IO.File]::ReadAllBytes( $tables ) )
			[System.IO.File]::WriteAllText( $locked, $code.Replace( 'Data = ""', "Data = `"$text`"" ) )
			$HasGtaV = $true
			Write-Host "Done."
		}
		catch { Write-Host "GTA V won't be there this time, because magic.dat couldn't be used: $($_.Exception.Message). GTA IV and RDR1 aren't affected. Run this again to try once more." -ForegroundColor Yellow }
		finally { if ( $fetched -and (Test-Path -LiteralPath $fetched) ) { Remove-Item -LiteralPath $fetched -Force } }
	}
}
elseif ( $As -eq "gtav" -or $Map -eq "gtav" ) { Write-Host "`nGTA V Enhanced wasn't found, so only the other games will be there." -ForegroundColor Yellow }
if ( $As -eq "gtav" -and -not $HasGtaV ) { $As = "gtaiv" }
if ( $Map -eq "gtav" -and -not $HasGtaV ) { $Map = "gtaiv" }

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
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage_layers.shader_c")) ) { Stop-With "The mount's shader for layered ground wasn't built, so GTA V's hills would be missing." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage_sky.shader_c")) ) { Stop-With "The mount's sky shader wasn't built, so the maps would have no sky." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage_lens.shader_c")) ) { Stop-With "The mount's lens shader wasn't built, so the maps would be too dark." }
if ( -not (Test-Path -LiteralPath (Join-Path $Sbox "game\mounts\RAGE\Assets\shaders\rage_special.shader_c")) ) { Write-Host "The shader for GTA V's special abilities wasn't built, so they'll have simpler colours." -ForegroundColor Yellow }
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
