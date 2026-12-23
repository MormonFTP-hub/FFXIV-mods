# Builds the replay on the efficiency cores, at idle priority.
$me = [Diagnostics.Process]::GetCurrentProcess()
$me.ProcessorAffinity = [IntPtr]4227858432
$me.PriorityClass = 'Idle'
dotnet build -c Release --nologo -v q $PSScriptRoot\replay.csproj
