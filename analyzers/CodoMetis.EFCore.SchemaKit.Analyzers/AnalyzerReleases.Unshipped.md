; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
SK2001 | SchemaKit.Declaration | Error | A conversion of what the lambda reads that can change the value, or a cast of it that a declaration does not take
SK2002 | SchemaKit.Declaration | Error | A cast around a compared enum that can change its value
SK2003 | SchemaKit.Declaration | Error | An enum compared with a number its type cannot hold
SK2004 | SchemaKit.Declaration | Error | An enum compared with anything but a value
SK2005 | SchemaKit.Declaration | Error | A method outside the spelling's tables, called on what the lambda reads
SK2006 | SchemaKit.Declaration | Error | An operator a declaration does not translate, over what the lambda reads
SK2007 | SchemaKit.Declaration | Error | A member of a scalar value that is outside the spelling's tables
SK2008 | SchemaKit.Declaration | Error | SQL written by hand that the template scan cannot read
SK2009 | SchemaKit.Declaration | Error | A char compared with a number no char has
SK2010 | SchemaKit.Declaration | Error | A value of a type the spelling writes no literal of, outside a comparison with a property or as a whole key
SK2011 | SchemaKit.Declaration | Error | A ?? that stands where a condition does
SK2012 | SchemaKit.Declaration | Error | A lambda under the role Path that is more than one property
SK2013 | SchemaKit.Declaration | Error | An OR in a condition under the role SqlServerFilter
SK2014 | SchemaKit.Declaration | Error | Something computed from a property, compared in a condition under the role SqlServerFilter
SK2015 | SchemaKit.Declaration | Error | Two properties compared in a condition under the role SqlServerFilter
SK2016 | SchemaKit.Declaration | Error | A value before the property in a condition under the role SqlServerFilter
SK2017 | SchemaKit.Declaration | Error | A null, or a property that can be null, handed to a method a declaration translates
SK2018 | SchemaKit.Declaration | Error | A value whose text is another in the database, concatenated in a condition
SK2019 | SchemaKit.Declaration | Error | An expression that reads the entity and has no translation in a declaration
