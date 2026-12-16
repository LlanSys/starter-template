using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;

namespace ST.Application.Utilities;

internal static partial class CacheLogDefinitions
{
    [LoggerMessage(EventId = 2000, Level = LogLevel.Debug, Message = "[Cache] HIT {Key}")]
    public static partial void LogCacheHit(ILogger logger, string key);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Debug, Message = "[Cache] MISS {Key}")]
    public static partial void LogCacheMiss(ILogger logger, string key);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "[Cache] BUMPED {SentinelKey} -> {Version}")]
    public static partial void LogCacheBumped(ILogger logger, string sentinelKey, string version);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Warning, Message = "Cache generation unavailable for {RequestType}. Reading from source.")]
    public static partial void LogCacheGenerationReadFailed(ILogger logger, string requestType, Exception exception);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Error, Message = "Cache invalidation failed after {RequestType} committed for {GenerationKey}")]
    public static partial void LogPostCommitInvalidationFailed(ILogger logger, string requestType, string generationKey, Exception exception);
}
