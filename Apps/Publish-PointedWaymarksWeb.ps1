# Define target directory
$browserDir = "M:\PointlessWaymarksPublications\PointedWaymarks"

Write-Host "`n=== Publishing PointedWaymarks Browser ===" -ForegroundColor Cyan

# Clean the Browser directory
if (Test-Path $browserDir) {
    Write-Host "Cleaning publish directory..."
    Get-ChildItem -Path $browserDir -Force -ErrorAction SilentlyContinue | 
        Remove-Item -Recurse -Force
} else {
    New-Item -ItemType Directory -Path $browserDir | Out-Null
}

# Publish the Browser App
Write-Host "Building and publishing PointedWaymarks Browser project..."
dotnet publish .\PointedWaymarks\PointedWaymarks.Browser\PointedWaymarks.Browser.csproj -c Release -o $browserDir

$licensePath = ".\PointedWaymarks\LICENSE.txt"
$noticesPath = ".\PointedWaymarks\THIRD_PARTY_NOTICES.md"
$destDirs = @($browserDir, "$browserDir\wwwroot") | Where-Object { Test-Path $_ }
foreach ($d in $destDirs) {
    if (Test-Path $licensePath) { Copy-Item -Path $licensePath -Destination $d -Force }
    if (Test-Path $noticesPath) { Copy-Item -Path $noticesPath -Destination $d -Force }
}

Write-Host "`nAll publishing steps completed successfully!" -ForegroundColor Green
