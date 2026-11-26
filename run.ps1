$project = Join-Path $PSScriptRoot 'src\DatosApi'
dotnet run --project $project @args
