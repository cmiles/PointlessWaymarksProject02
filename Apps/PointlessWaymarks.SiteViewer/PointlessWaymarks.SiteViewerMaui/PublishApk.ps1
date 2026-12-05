# Publish for sideloading - apk will end up in \bin\Release\net11.0-android\publish
# Currently using the signed version personally

# Generate the datestamp and set destination
$dateStamp = Get-Date -Format "yyyy-MM-dd-HH-mm"
$outputFolder = "M:\PointlessWaymarksPublications"

# Embed version marker file for runtime discovery
$rawDir = ".\Resources\Raw"
if (-not (Test-Path $rawDir)) { 
    New-Item -ItemType Directory -Path $rawDir -Force | Out-Null 
}
Remove-Item -Path "$rawDir\PublishVersion--*.txt" -Force -ErrorAction SilentlyContinue
Set-Content -Path "$rawDir\PublishVersion--$dateStamp.txt" -Value $dateStamp

# Run the publish command
Write-Host "Publishing PointlessWaymarks.SiteViewer MAUI Android app ($dateStamp)..." -ForegroundColor Cyan
dotnet publish -f net11.0-android -c Release -p:AndroidPackageFormat=apk -p:ApplicationDisplayVersion=$dateStamp -p:InformationalVersion=$dateStamp

if ($LASTEXITCODE -ne 0) { 
    throw ("Publish failed with exit code: " + $LASTEXITCODE) 
}

# Create destination directory if it doesn't exist
if (-not (Test-Path $outputFolder)) { 
    New-Item -ItemType Directory -Path $outputFolder | Out-Null 
}

# Find and copy the signed APK
$found = $false
Get-ChildItem -Path "bin\Release\net11.0-android" -Filter "*-Signed.apk" -Recurse | ForEach-Object {
    $newName = "$($_.BaseName)--$dateStamp$($_.Extension)"
    Copy-Item $_.FullName -Destination (Join-Path $outputFolder $newName) -Force
    Write-Host "Copied: $newName -> $outputFolder" -ForegroundColor Green
    $found = $true
}

if (-not $found) {
    Write-Host "Warning: No *-Signed.apk found in bin\Release\net11.0-android" -ForegroundColor Yellow
}
