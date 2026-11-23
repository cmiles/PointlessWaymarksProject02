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

Write-Host "`nAll publishing steps completed successfully!" -ForegroundColor Green
