; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
KP0001 | KetPsi.EntityFrameworkCore | Error | Generator failure
KP0002 | KetPsi.EntityFrameworkCore | Error | Interceptors are not enabled
KP0010 | KetPsi.EntityFrameworkCore | Warning | Query runs through EF Core
KP0011 | KetPsi.EntityFrameworkCore | Error | Query can't fall back to EF Core
KP0012 | KetPsi.EntityFrameworkCore | Warning | EF Core fallback ignored under Native AOT
KP1001 | KetPsi.EntityFrameworkCore | Error | Query operator not supported
KP1002 | KetPsi.EntityFrameworkCore | Error | Include path not supported
KP1004 | KetPsi.EntityFrameworkCore | Error | Raw SQL result type not supported
KP1005 | KetPsi.EntityFrameworkCore | Error | Lambda expression required
KP1006 | KetPsi.EntityFrameworkCore | Error | Operator overload not supported
KP1007 | KetPsi.EntityFrameworkCore | Error | Operator not supported after Select
KP1008 | KetPsi.EntityFrameworkCore | Error | Operator not supported on groups
KP1009 | KetPsi.EntityFrameworkCore | Error | Query syntax not supported
KP2001 | KetPsi.EntityFrameworkCore | Error | Expression not supported
KP2002 | KetPsi.EntityFrameworkCore | Error | Navigation not supported
KP2003 | KetPsi.EntityFrameworkCore | Error | Method or member not supported
KP2004 | KetPsi.EntityFrameworkCore | Error | EF.Functions not supported
KP2005 | KetPsi.EntityFrameworkCore | Error | Collection query not supported
KP2006 | KetPsi.EntityFrameworkCore | Error | Property comparison not supported
KP2007 | KetPsi.EntityFrameworkCore | Error | Value not supported
KP2008 | KetPsi.EntityFrameworkCore | Error | Order key not supported
KP2009 | KetPsi.EntityFrameworkCore | Error | Projection not supported
KP2010 | KetPsi.EntityFrameworkCore | Error | GroupBy key not supported
KP2011 | KetPsi.EntityFrameworkCore | Error | Group expression not supported
KP2012 | KetPsi.EntityFrameworkCore | Error | Join not supported
KP2013 | KetPsi.EntityFrameworkCore | Error | ExecuteUpdate setter not supported
KP3001 | KetPsi.EntityFrameworkCore | Error | Property type not supported
KP3002 | KetPsi.EntityFrameworkCore | Error | Value converter not supported
KP3003 | KetPsi.EntityFrameworkCore | Error | Owned, complex or JSON mapping not supported
KP3004 | KetPsi.EntityFrameworkCore | Error | Entity cannot be constructed
KP3005 | KetPsi.EntityFrameworkCore | Error | Query filter not translatable
