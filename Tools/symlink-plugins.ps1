param(
    [string]$RockPluginsPath,
    [string]$PluginsRepoPath
)

# Links each plugin's org_secc\<BlockFolder> into RockWeb\Plugins\org_secc as a
# directory junction. Junctions need no administrator rights, no Developer Mode,
# and work from Windows PowerShell 5.1 and PowerShell 7 alike; a true symlink
# needs elevation (5.1) or Developer Mode (7). Every link here is a folder on a
# local NTFS drive, which is all a junction needs. The file keeps its old name
# because other scripts and docs call it by that name.

function Prompt-ForPath([string]$message)
{
    do
    {
        $path = Read-Host $message
    } while (-not $path)
    $path
}

if (-not $RockPluginsPath)
{
    $RockPluginsPath = Prompt-ForPath "Enter path to RockWeb\Plugins (e.g. C:\Rock\RockWeb\Plugins)"
}
if (-not $PluginsRepoPath)
{
    $PluginsRepoPath = Prompt-ForPath "Enter path to Plugins repo root (e.g. C:\Users\you\source\repos\RockPlugins-16)"
}

$rockOrgSeccPath = Join-Path $RockPluginsPath "org_secc"
$pluginsRoot     = Join-Path $PluginsRepoPath "Plugins"

if (-not (Test-Path $pluginsRoot))
{
    Write-Error "Plugins folder not found at $pluginsRoot"
    exit 1
}

if (-not (Test-Path $rockOrgSeccPath))
{
    New-Item -ItemType Directory -Path $rockOrgSeccPath | Out-Null
    Write-Host "Created $rockOrgSeccPath"
}

$failed = 0

Get-ChildItem -Path $pluginsRoot -Directory | ForEach-Object {
    $pluginFolder     = $_.FullName
    $pluginOrgSecc    = Join-Path $pluginFolder "org_secc"

    if (-not (Test-Path $pluginOrgSecc)) { return }

    Get-ChildItem -Path $pluginOrgSecc -Directory | ForEach-Object {
        $targetFolder = $_.FullName
        $linkName     = $_.Name
        $linkPath     = Join-Path $rockOrgSeccPath $linkName

        # Test-Path resolves link targets, so a broken link reports $false and
        # New-Item would then fail on the existing path; Get-Item -Force sees the
        # link itself regardless of target state. Existing symlinks from older
        # setups are left as they are.
        $existing = Get-Item -LiteralPath $linkPath -Force -ErrorAction SilentlyContinue
        if ($existing)
        {
            # Two plugins can ship a block folder with the same name (e.g. org_secc\Workflow
            # in both org.secc.Workflow and org.secc.WorkflowLauncher). Only one can be linked;
            # say so rather than skipping quietly. Target is a string[] in 5.1, a string in 7.
            $existingTarget = [string](@($existing.Target)[0])
            if ($existing.LinkType -and $existingTarget -and
                ($existingTarget.TrimEnd('\') -ne $targetFolder.TrimEnd('\')))
            {
                Write-Warning ("Not linked: $targetFolder - $linkPath already links to $existingTarget " +
                    "(two plugins have a block folder named '$linkName').")
            }
            else
            {
                Write-Host "Skipping (exists): $linkPath"
            }
            return
        }

        try
        {
            New-Item -ItemType Junction -Path $linkPath -Target $targetFolder -ErrorAction Stop | Out-Null
            Write-Host "Linked $linkPath -> $targetFolder"
        }
        catch
        {
            $script:failed++
            Write-Warning "Could not link $linkPath -> ${targetFolder}: $($_.Exception.Message)"
        }
    }
}

if ($failed -gt 0)
{
    Write-Error ("$failed block folder(s) could not be linked. Junctions need both folders on a local " +
        "NTFS drive (not a network share or a FAT/exFAT drive).")
    exit 1
}

Write-Host "Done."
