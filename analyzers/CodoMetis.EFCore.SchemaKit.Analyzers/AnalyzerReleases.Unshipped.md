; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
SK2001 | SchemaKit.Declaration | Error | A conversion of what the lambda reads that can change the value
SK2002 | SchemaKit.Declaration | Error | A cast around a compared enum that can change its value
SK2003 | SchemaKit.Declaration | Error | An enum compared with a number its type cannot hold
SK2004 | SchemaKit.Declaration | Error | An enum compared with anything but a value
