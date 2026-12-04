# Builds the Food Split Android app (APK) from the web app in ../docs.
# Needs Java 21 and the Android SDK (platform 35 + build tools 35), e.g. from Android Studio.
# Output: ..\FoodSplit.apk  -> copy it to the phone and open it to install.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Java: JAVA_HOME if set, else Android Studio's bundled Java, else a JDK 21 under AppData\Local\AndroidBuildTools
if (-not $env:JAVA_HOME) {
  $candidates = @("$env:ProgramFiles\Android\Android Studio\jbr") +
    @(Get-ChildItem "$env:LOCALAPPDATA\AndroidBuildTools\jdk" -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending | ForEach-Object FullName) +
    @(Get-ChildItem "$env:ProgramFiles\Microsoft" -Directory -Filter "jdk-21*" -ErrorAction SilentlyContinue | ForEach-Object FullName)
  $env:JAVA_HOME = $candidates | Where-Object { Test-Path "$_\bin\java.exe" } | Select-Object -First 1
}
if (-not $env:ANDROID_HOME) { $env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk" }
if (-not (Test-Path "$env:JAVA_HOME\bin\java.exe")) { throw "Java not found. Install Android Studio and open it once (it finishes setup)." }
if (-not (Test-Path $env:ANDROID_HOME)) { throw "Android SDK not found at $env:ANDROID_HOME. Open Android Studio once and finish its setup wizard." }
Set-Content android\local.properties ("sdk.dir=" + ($env:ANDROID_HOME -replace '\\', '\\\\'))

npm run sync
if ($LASTEXITCODE -ne 0) { throw "Copying the web app into the Android project failed" }

Push-Location android
.\gradlew.bat assembleDebug --console=plain
$code = $LASTEXITCODE
Pop-Location
if ($code -ne 0) { throw "Android build failed" }

$apk = "android\app\build\outputs\apk\debug\app-debug.apk"
Copy-Item $apk ..\FoodSplit.apk -Force
Write-Host "Built: $((Resolve-Path ..\FoodSplit.apk).Path)"
