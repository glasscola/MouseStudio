param(
    [Parameter(Mandatory=$true)][string]$Output,
    [Parameter(Mandatory=$true)][string]$Work,
    [string]$Python = 'python',
    [switch]$ImageOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$vendor = Join-Path $root 'original'
$workPath = [IO.Path]::GetFullPath($Work)
if (Test-Path -LiteralPath $workPath) { throw 'Choose an empty work path.' }
$null = New-Item -ItemType Directory -Path $workPath
$dest = [IO.Path]::GetFullPath($Output)
$null = New-Item -ItemType Directory -Path $dest -Force

function Replace-Entry([string]$Text,[string]$Old,[string]$New) {
    if (!$Text.Contains($Old)) { throw "Upstream UI hook changed: $Old" }
    return $Text.Replace($Old,$New)
}

$image = Join-Path $workPath 'ImageMacro'
Copy-Item -LiteralPath (Join-Path $vendor 'ImageMacro') -Destination $image -Recurse
Copy-Item -LiteralPath (Join-Path $vendor 'Bridge/ImageMacroHost.py') -Destination (Join-Path $image 'src')
Copy-Item -LiteralPath (Join-Path $root 'src/MouseStudio/Recognition/worker.py') -Destination (Join-Path $image 'src/legacy_worker.py')
$spec = Join-Path $image 'ImageMacro.spec'
$text = [IO.File]::ReadAllText($spec)
$text = Replace-Entry $text "source / 'app.py'" "source / 'ImageMacroHost.py'"
$text = Replace-Entry $text "name='Image Macro'" "name='ImageMacro'"
$text = Replace-Entry $text 'console=False' 'console=True'
[IO.File]::WriteAllText($spec,$text)
& $Python -m PyInstaller --noconfirm --distpath $dest --workpath (Join-Path $workPath 'python-obj') $spec
if ($LASTEXITCODE -ne 0) { throw 'Original Image Macro build failed.' }
if ($ImageOnly) { return }

$macro = Join-Path $workPath 'AutoMacro'
Copy-Item -LiteralPath (Join-Path $vendor 'AutoMacro') -Destination $macro -Recurse
Copy-Item -LiteralPath (Join-Path $vendor 'Bridge/AutoMacroHost.cs') -Destination $macro
$path = Join-Path $macro 'Storage.cs'
$text = [IO.File]::ReadAllText($path)
$text = Replace-Entry $text 'string Home=Path.Combine(' 'string Home=Environment.GetEnvironmentVariable("MULTIMOUSE_ORIGINAL_STORAGE")??Path.Combine('
[IO.File]::WriteAllText($path,$text)

$path = Join-Path $macro 'App.cs'
$text = [IO.File]::ReadAllText($path)
$startupHook = @'
            if(args.Length==4&&args[0]=="--numbered-workspace") {
                Desk.WorkspaceCommands=args[1];
                Environment.SetEnvironmentVariable("MULTIMOUSE_ORIGINAL_STORAGE",args[2]);
                var workspaceDesk=new Desk(false);
                workspaceDesk.StartWorkspaceBridge(Int32.Parse(args[3]));
                app.Run(workspaceDesk);
                return;
            }
'@
$text = Replace-Entry $text '            bool background=args.Contains("--background");' ($startupHook+[Environment]::NewLine+'            bool background=args.Contains("--background");')
$text = Replace-Entry $text '            if(args.Length>1)File.WriteAllText(args[1]+".error",e.ToString());' @'
            if(args.Length==4&&args[0]=="--numbered-workspace") {
                try {
                    string message=e.Message.Replace("\r"," ").Replace("\n"," ");
                    File.WriteAllText(Path.Combine(args[1],"error.txt"),message+Environment.NewLine+e);
                } catch(IOException) {}
                catch(UnauthorizedAccessException) {}
            }
            else if(args.Length>1)File.WriteAllText(args[1]+".error",e.ToString());
'@
$text = Replace-Entry $text '    void Note(string message,bool error=false) {' @'
    void Note(string message,bool error=false) {
        if(WorkspaceCommands!=null && error) workspaceError=message.Replace("\r"," ").Replace("\n"," ");
'@
$text = Replace-Entry $text '        Player player=null;' ('        if(!EnterWorkspaceTurn())return;'+[Environment]::NewLine+'        Player player=null;')
$text = Replace-Entry $text '            if(ticket==serial) {' ('            if(ticket==serial) {'+[Environment]::NewLine+'                LeaveWorkspaceTurn();')
$text = Replace-Entry $text 'serial++;pending=false;active=null;Buttons();' 'serial++;pending=false;active=null;LeaveWorkspaceTurn();Buttons();'
$text = Replace-Entry $text '    string Register(string changedKey=null) {' ('    string Register(string changedKey=null) {'+[Environment]::NewLine+'        if(WorkspaceCommands!=null)return null;')
[IO.File]::WriteAllText($path,$text)
& (Join-Path $macro 'Build.ps1') -FileName 'AutoMacro.exe'
if ($LASTEXITCODE -ne 0) { throw 'Original Auto Macro build failed.' }
$clickFolder = Join-Path $dest 'AutoMacro'
$null = New-Item -ItemType Directory -Path $clickFolder -Force
Copy-Item -LiteralPath (Join-Path $workPath 'outputs/AutoMacro.exe') -Destination $clickFolder
