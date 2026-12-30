#Requires -Version 7
<#
.SYNOPSIS
    Publishes the application in the "publish" folder, then installs it on the router: certificate, application and site.
.DESCRIPTION
    Can be run again at any time, on a reset router as well as to deliver a new version.
    The sources are those of a commit, never the files being edited. By default it is the last commit that changed
    <Version> in Client/Vault.Client.csproj, that is the last version made to be delivered.
.PARAMETER Revision
    The commit, branch or tag to publish instead of the last version.
.PARAMETER PublishOnly
    Fills the "publish" folder without contacting the router.
.EXAMPLE
    pwsh Tools/Router/deploy.ps1
#>
[CmdletBinding()]
param(
    [string]$Revision,
    [switch]$PublishOnly
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$publish = Join-Path $root 'publish'
$project = 'Client/Vault.Client.csproj'

function Stop-Deployment([string]$Message) {
    Write-Host "ARRÊT : $Message" -ForegroundColor Red
    exit 1
}

# 1. Settings, checked before the long steps
if (-not $PublishOnly) {
    $settingsPath = Join-Path $PSScriptRoot 'settings.sh'
    if (-not (Test-Path $settingsPath)) {
        Stop-Deployment 'Tools/Router/settings.sh est absent : copier settings.example.sh sous ce nom et l''adapter.'
    }
    $settingsText = Get-Content $settingsPath -Raw
    if ($settingsText.Contains("`r")) {
        Stop-Deployment 'settings.sh a des fins de ligne Windows (CRLF) : l''enregistrer en LF.'
    }
    $settings = @{}
    foreach ($match in [regex]::Matches($settingsText, '(?m)^(\w+)=([^\s#]*)')) {
        $settings[$match.Groups[1].Value] = $match.Groups[2].Value.Trim('"', "'")
    }
    $lan = $settings['LAN']
    if (-not $lan -or -not $settings['SITE'] -or -not $settings['DOMAIN']) {
        Stop-Deployment 'DOMAIN, SITE ou LAN manque dans settings.sh.'
    }
    $site = $settings['SITE'].Replace('${DOMAIN}', $settings['DOMAIN']).Replace('$DOMAIN', $settings['DOMAIN'])
}

# 2. Sources of the version to deliver
if (-not $Revision) {
    $Revision = git -C $root log -1 --format=%H '-G<Version>' -- $project
}
$commit = git -C $root rev-parse --verify --quiet "$Revision^{commit}"
if (-not $commit) {
    Stop-Deployment "version introuvable dans Git : $Revision"
}
$version = [regex]::Match((git -C $root show "${commit}:$project" | Out-String), '<Version>(.*?)</Version>').Groups[1].Value
Write-Host "Version $version ($(git -C $root log -1 --format='%h, %ad' --date=short $commit))"

$work = Join-Path ([IO.Path]::GetTempPath()) "coffre-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
$sources = Join-Path $work 'src'
$output = Join-Path $work 'out'
New-Item -ItemType Directory -Path $sources | Out-Null
try {
    git -C $root archive --format=tar -o "$work/src.tar" $commit
    if ($LASTEXITCODE -ne 0) { Stop-Deployment 'lecture des sources impossible.' }
    & "$env:SystemRoot/System32/tar.exe" -xf "$work/src.tar" -C $sources
    if ($LASTEXITCODE -ne 0) { Stop-Deployment 'extraction des sources impossible.' }

    # 3. Publication; the previous one is only replaced when the new one is complete
    dotnet publish (Join-Path $sources 'Client') -c Release -o $output
    if ($LASTEXITCODE -ne 0) { Stop-Deployment 'la publication a échoué : le dossier publish n''a pas changé.' }
    foreach ($name in 'index.html', 'service-worker.js', 'service-worker-assets.js', '_framework') {
        if (-not (Test-Path (Join-Path $output "wwwroot/$name"))) {
            Stop-Deployment "$name manque dans la publication : le dossier publish n'a pas changé."
        }
    }
    if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
    Copy-Item $output $publish -Recurse
    Write-Host "OK    Version $version publiée dans $publish" -ForegroundColor Green
    if ($PublishOnly) { exit 0 }

    # 4. Router: one password for the copy, one for the installation, and the DuckDNS token on a reset router
    $archive = Join-Path $work 'coffre-app.tar.gz'
    & "$env:SystemRoot/System32/tar.exe" --format ustar -czf $archive --exclude '*.br' -C (Join-Path $publish 'wwwroot') .
    if ($LASTEXITCODE -ne 0) { Stop-Deployment 'archive de l''application impossible à créer.' }
    Write-Host "Copie vers le routeur ($lan) : son mot de passe d'administration est demandé deux fois."
    $scripts = 'settings.sh', 'certificate.sh', 'application.sh', 'site.sh' | ForEach-Object { Join-Path $PSScriptRoot $_ }
    scp -O @scripts $archive "root@${lan}:/tmp/"
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'Si le message parle d''une identité changée (« REMOTE HOST IDENTIFICATION HAS CHANGED ») et que le routeur vient d''être réinitialisé :'
        Write-Host "  ssh-keygen -R $lan"
        Stop-Deployment 'copie impossible.'
    }
    ssh -t "root@$lan" 'sh /tmp/certificate.sh && sh /tmp/application.sh /tmp/coffre-app.tar.gz && sh /tmp/site.sh'
    if ($LASTEXITCODE -ne 0) { Stop-Deployment 'installation interrompue : corriger la cause affichée ci-dessus, puis relancer ce script.' }

    # 5. Same address as the browsers, with the DNS and the certificate checks of this computer
    try {
        $served = (Invoke-WebRequest "https://$site/" -TimeoutSec 20).RawContentStream.ToArray()
    }
    catch {
        Stop-Deployment "le routeur est prêt, mais https://$site/ ne répond pas depuis ce PC ($($_.Exception.Message)). Vérifier la protection « DNS rebinding » du routeur, et que le PC utilise son DNS."
    }
    $expected = [IO.File]::ReadAllBytes((Join-Path $publish 'wwwroot/index.html'))
    if ([Convert]::ToBase64String($served) -ne [Convert]::ToBase64String($expected)) {
        Stop-Deployment "https://$site/ ne donne pas la version publiée."
    }
    Write-Host "OK    Version $version en ligne : https://$site/" -ForegroundColor Green
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
