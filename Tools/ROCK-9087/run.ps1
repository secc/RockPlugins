<#
.SYNOPSIS
    Runs the SECC plugins on an old and a new Rock site on this computer and shows what differs.

.DESCRIPTION
    Starts both sites in IIS Express, runs the checks against each, compares the output and stops the sites.
    Refuses to start a site whose connection string is not LocalDB. Starting a new Rock version upgrades
    the database it points at, so this check comes before anything else.

.PARAMETER Check
    Names of the checks to run (files in checks\). Default: all.

.PARAMETER NewOnly
    Runs only the new site and compares it with the saved results in baseline\. Works for the checks that bring
    their own data (actions and jobs).

.PARAMETER SaveBaseline
    Saves the old site's results of the actions and jobs checks to baseline\.

.PARAMETER KeepRunning
    Leaves the sites running, so that the next run starts faster. The upgrade-check folders stay too, because
    ASP.NET restarts a site when a folder is deleted. A later run without this switch cleans both up.

.EXAMPLE
    .\run.ps1
.EXAMPLE
    .\run.ps1 actions,jobs -KeepRunning
#>
[CmdletBinding()]
param(
    [Parameter( Position = 0 )] [string[]] $Check,
    [switch] $NewOnly,
    [switch] $SaveBaseline,
    [switch] $KeepRunning
)

$ErrorActionPreference = 'Stop'
$selfContained = 'actions', 'jobs'
$configFile = Join-Path $PSScriptRoot 'config.local.json'
if ( -not ( Test-Path $configFile ) ) { throw 'Copy config.example.json to config.local.json and fill it in.' }
if ( -not ( Test-Path ( Join-Path $PSScriptRoot 'node_modules\playwright-core' ) ) ) { throw "Run 'npm install' in $PSScriptRoot first." }
$config = Get-Content $configFile -Raw | ConvertFrom-Json

$all = ( Get-ChildItem ( Join-Path $PSScriptRoot 'checks\*.js' ) ).BaseName
$Check = $Check -split ',' | Where-Object { $_ }
if ( -not $Check ) { $Check = if ( $NewOnly ) { $selfContained } else { $all } }
$unknown = $Check | Where-Object { $_ -notin $all }
if ( $unknown ) { throw "Unknown check: $( $unknown -join ', ' ). There are: $( $all -join ', ' )" }
if ( $NewOnly -and ( $Check | Where-Object { $_ -notin $selfContained } ) ) { throw "-NewOnly works for: $( $selfContained -join ', ' )" }

$sites = @( foreach ( $name in 'old', 'new' ) {
    if ( $NewOnly -and $name -eq 'old' ) { continue }
    [pscustomobject]@{ Name = $name; Path = ( Resolve-Path $config.$name.path ).Path.TrimEnd( '\' ); Port = [int] $config.$name.port; Process = $null; Started = $false }
} )

# Before anything is started: LocalDB only.
foreach ( $site in $sites ) {
    $file = Join-Path $site.Path 'web.ConnectionStrings.config'
    $connections = @( ( [xml] ( Get-Content $file -Raw ) ).SelectNodes( '//add' ) )
    if ( -not $connections ) { throw "No connection string in $file" }
    foreach ( $connection in $connections ) {
        $server = ( New-Object System.Data.Common.DbConnectionStringBuilder -Property @{ ConnectionString = $connection.connectionString } )
        $server = @( 'Data Source', 'Server', 'Address', 'Addr', 'Network Address' ) | Where-Object { $server.ContainsKey( $_ ) } | ForEach-Object { $server[$_] }
        if ( @( $server ).Count -ne 1 -or $server -notlike '(localdb)\*' ) {
            throw "$( $site.Name ) site: connection '$( $connection.name )' is not LocalDB. These checks never run against a shared database."
        }
    }
}

$results = Join-Path $PSScriptRoot 'results'
$exitCode = 1
try {
    foreach ( $site in $sites ) {
        $probes = Join-Path $site.Path 'upgrade-check'
        New-Item -ItemType Directory -Force $probes, ( Join-Path $results $site.Name ) | Out-Null
        Copy-Item ( Join-Path $PSScriptRoot 'probe\*' ) $probes -Force

        $listener = Get-NetTCPConnection -LocalPort $site.Port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
        if ( $listener ) {
            $running = Get-CimInstance Win32_Process -Filter "Name='iisexpress.exe'" | Where-Object { $_.CommandLine -like "*/path:$( $site.Path )*" -and $_.CommandLine -like "*/port:$( $site.Port )*" }
            if ( -not $running ) { throw "Port $( $site.Port ) is in use by something else." }
            $site.Process = Get-Process -Id $running.ProcessId
        }
        else {
            $site.Process = Start-Process "$env:ProgramFiles\IIS Express\iisexpress.exe" -ArgumentList "`"/path:$( $site.Path )`"", "/port:$( $site.Port )", '/clr:v4.0', '/systray:false' -WindowStyle Hidden -PassThru
            $site.Started = $true
        }
    }

    Write-Host 'Waiting for the sites (a cold start takes about two minutes)...'
    $run = {
        $site = $_
        $here = $using:PSScriptRoot
        $base = "http://localhost:$( $site.Port )"
        $deadline = ( Get-Date ).AddMinutes( 6 )
        do {
            if ( $site.Process.HasExited ) { return "$( $site.Name ): the site stopped" }
            $up = try { ( Invoke-WebRequest "$base/api/Auth/Login" -Method Post -ContentType 'application/json' -Body ( @{ Username = ''; Password = '' } | ConvertTo-Json ) -SkipHttpErrorCheck -TimeoutSec 300 ).StatusCode -lt 500 } catch { Start-Sleep 2; $false }
        } until ( $up -or ( Get-Date ) -gt $deadline )
        if ( -not $up ) { return "$( $site.Name ): the site did not start" }

        foreach ( $check in $using:Check ) {
            $timer = [Diagnostics.Stopwatch]::StartNew()
            $file = Join-Path $here "results\$( $site.Name )\$check.txt"
            $errors = "$file.err"
            $process = Start-Process node -ArgumentList 'run-check.js', $check, $base -WorkingDirectory $here -RedirectStandardOutput $file -RedirectStandardError $errors -NoNewWindow -Wait -PassThru
            $message = "$( Get-Content $errors -Raw )".Trim()
            Remove-Item $errors -ErrorAction SilentlyContinue
            if ( $process.ExitCode -ne 0 ) { Add-Content $file "($message)" }
            "{0,-4} {1,-13} {2,4:n0} s  {3}" -f $site.Name, $check, $timer.Elapsed.TotalSeconds, $message
        }
    }
    $sites | ForEach-Object -Parallel $run | ForEach-Object { Write-Host $_ }

    if ( $SaveBaseline ) {
        $version = ( Get-Item ( Join-Path $sites[0].Path 'Bin\Rock.dll' ) ).VersionInfo.FileVersion
        Write-Host "Saving the old site's results (Rock $version)"
        foreach ( $name in $Check | Where-Object { $_ -in $selfContained } ) { Copy-Item ( Join-Path $results "old\$name.txt" ) ( Join-Path $PSScriptRoot "baseline\$name.txt" ) }
    }

    & node ( Join-Path $PSScriptRoot 'compare.js' ) ( $NewOnly ? 'baseline' : 'results/old' ) 'results/new' @Check
    $exitCode = $LASTEXITCODE
}
finally {
    foreach ( $site in $sites ) {
        if ( $KeepRunning ) { continue }
        if ( $site.Process ) {
            Stop-Process -Id $site.Process.Id -Force -ErrorAction SilentlyContinue
            $site.Process.WaitForExit( 15000 ) | Out-Null
        }

        $probes = Join-Path $site.Path 'upgrade-check'
        if ( Test-Path $probes ) { Remove-Item $probes -Recurse -Force }
    }
}

exit $exitCode
