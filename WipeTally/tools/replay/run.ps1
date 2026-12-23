# Runs the replay on the efficiency cores, at idle priority.
$me = [Diagnostics.Process]::GetCurrentProcess()
$me.ProcessorAffinity = [IntPtr]4227858432
$me.PriorityClass = 'Idle'
dotnet run -c Release --project $PSScriptRoot -- @args
