# 1. Define your paths
$projectPath = ".\PointedWaymarks\PointedWaymarks.Photino\PointedWaymarks.Photino.csproj"
$targetDir = "M:\PointlessWaymarksPublications\PointedWaymarksWin"
# Define the source path for the icon
$iconPath = ".\PointedWaymarks\PointedWaymarks.Photino\app.ico" 

# Capture start timestamp for publication versioning
$version = Get-Date -Format "yyyy-MM-dd-HH-mm"
Write-Host "Publish Version Timestamp: $version" -ForegroundColor Green

# 2. Clear the target directory if it exists, or create it if it doesn't
if (Test-Path $targetDir) {
    Write-Host "Clearing existing files in $targetDir..." -ForegroundColor Yellow
    Remove-Item -Path "$targetDir\*" -Recurse -Force -ErrorAction SilentlyContinue
} else {
    Write-Host "Creating target directory $targetDir..." -ForegroundColor Yellow
    New-Item -ItemType Directory -Path $targetDir | Out-Null
}

# 3. Run the publish command directly to the output directory
Write-Host "Publishing OpenSilver Photino app..." -ForegroundColor Cyan

dotnet publish $projectPath -c Release -r win-x64 --self-contained true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $targetDir

# 4. Copy the icon and write version marker to the publish target directory
if (Test-Path $iconPath) {
    Write-Host "Copying app.ico to publish target..." -ForegroundColor Cyan
    Copy-Item -Path $iconPath -Destination $targetDir -Force
} else {
    Write-Host "Warning: app.ico not found at $iconPath" -ForegroundColor Red
}

$licensePath = ".\PointedWaymarks\LICENSE.txt"
if (Test-Path $licensePath) {
    Write-Host "Copying LICENSE.txt to publish target..." -ForegroundColor Cyan
    Copy-Item -Path $licensePath -Destination $targetDir -Force
}

$noticesPath = ".\PointedWaymarks\THIRD_PARTY_NOTICES.md"
if (Test-Path $noticesPath) {
    Write-Host "Copying THIRD_PARTY_NOTICES.md to publish target..." -ForegroundColor Cyan
    Copy-Item -Path $noticesPath -Destination $targetDir -Force
}

$topoStyle = ".\PointedWaymarks\PointedWaymarks\topo_style.json"
if (Test-Path $topoStyle) {
    Write-Host "Copying topo_style.json to publish target..." -ForegroundColor Cyan
    Copy-Item -Path $topoStyle -Destination $targetDir -Force
}

Write-Host "Writing PublishVersion marker to publish target..." -ForegroundColor Cyan
Set-Content -Path "$targetDir\PublishVersion--$version.txt" -Value $version

# Also update wwwroot in project so local builds/debug have a version file
$photinoWwwroot = ".\PointedWaymarks\PointedWaymarks.Photino\wwwroot"
if (Test-Path $photinoWwwroot) {
    Remove-Item -Path "$photinoWwwroot\PublishVersion--*.txt" -Force -ErrorAction SilentlyContinue
    Set-Content -Path "$photinoWwwroot\PublishVersion--$version.txt" -Value $version
}

# 5. Compile the Inno Setup Installer with Version definition
Write-Host "Compiling Inno Setup Installer with Version $version..." -ForegroundColor Cyan
& "C:\Program Files\Inno Setup 7\ISCC.exe" "/DVersion=$version" ".\Publish-InnoSetupInstaller-PointedWaymarksWin.iss"

if ($lastexitcode -ne 0) { throw ("Exec failed with exit code: " + $lastexitcode) }
