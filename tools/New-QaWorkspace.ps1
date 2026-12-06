$ErrorActionPreference='Stop'
$id=[Guid]::NewGuid().ToString('N')
$path=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) ("Temp/WSNexusQA-"+$id)
$root=New-Item -ItemType Directory -Path $path -ErrorAction Stop
[IO.File]::WriteAllText((Join-Path $root.FullName 'qa.identity'),"WSNexusQA/1 $id")
[pscustomobject]@{Root=$root.FullName;Id=$id;Arguments=@('--qa-workspace',$root.FullName,'--qa-id',$id)}
