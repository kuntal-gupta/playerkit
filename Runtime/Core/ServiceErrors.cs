using System;
using System.Threading.Tasks;

namespace PlayerKit
{
    /// <summary>Turns Unity Gaming Services exceptions into <see cref="PlayerResult"/> failures.</summary>
    internal static class ServiceErrors
    {
        internal static PlayerResult FromException(Exception e, string action)
        {
            var (error, retryAfter) = Classify(e);
            var message = $"{action} failed: {Describe(e)}";
            if (error == PlayerError.Offline || error == PlayerError.RateLimited) PlayerKitSettings.Log(message);
            else PlayerKitSettings.Warn(message);
            return PlayerResult.Fail(error, message, retryAfter);
        }

        internal static PlayerResult<T> FromException<T>(Exception e, string action) =>
            PlayerResult<T>.From(FromException(e, action));

        private static string Describe(Exception e)
        {
            if (e is AggregateException aggregate && aggregate.InnerException != null) e = aggregate.InnerException;
            return e.Message;
        }

        internal static (PlayerError error, float retryAfter) Classify(Exception e)
        {
            if (e is AggregateException aggregate && aggregate.InnerException != null) e = aggregate.InnerException;
            if (e is TaskCanceledException || e is OperationCanceledException) return (PlayerError.Offline, 0);

#if PLAYERKIT_CLOUDSAVE
            if (e is Unity.Services.CloudSave.CloudSaveRateLimitedException cloudRate)
                return (PlayerError.RateLimited, cloudRate.RetryAfter);
            if (e is Unity.Services.CloudSave.CloudSaveException cloud)
                return (FromCloudSaveReason(cloud.Reason, cloud.ErrorCode), 0);
#endif
#if PLAYERKIT_LEADERBOARDS
            if (e is Unity.Services.Leaderboards.Exceptions.LeaderboardsRateLimitedException boardRate)
                return (PlayerError.RateLimited, boardRate.RetryAfter);
            if (e is Unity.Services.Leaderboards.Exceptions.LeaderboardsException board)
                return (FromLeaderboardsReason(board.Reason, board.ErrorCode), 0);
#endif
#if PLAYERKIT_AUTH
            if (e is Unity.Services.Authentication.AuthenticationException auth)
                return (FromAuthCode(auth.ErrorCode), 0);
#endif
#if PLAYERKIT_CORE
            if (e is Unity.Services.Core.ServicesInitializationException) return (PlayerError.NotAvailable, 0);
            if (e is Unity.Services.Core.RequestFailedException failed)
                return (ServiceErrorCodes.ToPlayerError(failed.ErrorCode), 0);
#endif
            if (e is ArgumentException) return (PlayerError.InvalidInput, 0);
            return (PlayerError.Unknown, 0);
        }

#if PLAYERKIT_CLOUDSAVE
        private static PlayerError FromCloudSaveReason(Unity.Services.CloudSave.CloudSaveExceptionReason reason, int code)
        {
            switch (reason)
            {
                case Unity.Services.CloudSave.CloudSaveExceptionReason.NoInternetConnection: return PlayerError.Offline;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.ProjectIdMissing:     return PlayerError.NotConfigured;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.PlayerIdMissing:
                case Unity.Services.CloudSave.CloudSaveExceptionReason.AccessTokenMissing:   return PlayerError.NotSignedIn;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.InvalidArgument:
                case Unity.Services.CloudSave.CloudSaveExceptionReason.KeyLimitExceeded:     return PlayerError.InvalidInput;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.Unauthorized:         return PlayerError.Unauthorized;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.NotFound:             return PlayerError.NotFound;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.TooManyRequests:      return PlayerError.RateLimited;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.ServiceUnavailable:   return PlayerError.ServiceError;
                case Unity.Services.CloudSave.CloudSaveExceptionReason.Conflict:             return PlayerError.Conflict;
                default:                                                                     return ServiceErrorCodes.ToPlayerError(code);
            }
        }
#endif

#if PLAYERKIT_LEADERBOARDS
        private static PlayerError FromLeaderboardsReason(Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason reason, int code)
        {
            switch (reason)
            {
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.NoInternetConnection: return PlayerError.Offline;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.ProjectIdMissing:     return PlayerError.NotConfigured;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.PlayerIdMissing:
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.AccessTokenMissing:   return PlayerError.NotSignedIn;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.InvalidArgument:      return PlayerError.InvalidInput;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.Unauthorized:         return PlayerError.Unauthorized;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.LeaderboardNotFound:  return PlayerError.NotConfigured;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.EntryNotFound:
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.NotFound:             return PlayerError.NotFound;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.TooManyRequests:      return PlayerError.RateLimited;
                case Unity.Services.Leaderboards.Exceptions.LeaderboardsExceptionReason.ServiceUnavailable:   return PlayerError.ServiceError;
                default:                                                                                       return ServiceErrorCodes.ToPlayerError(code);
            }
        }
#endif

#if PLAYERKIT_AUTH
        // AuthenticationErrorCodes are static readonly fields, so they can't be switch cases.
        private static PlayerError FromAuthCode(int code)
        {
            if (code == Unity.Services.Authentication.AuthenticationErrorCodes.BannedUser ||
                code == Unity.Services.Authentication.AuthenticationErrorCodes.InvalidSessionToken ||
                code == Unity.Services.Authentication.AuthenticationErrorCodes.EnvironmentMismatch)
                return PlayerError.Unauthorized;
            if (code == Unity.Services.Authentication.AuthenticationErrorCodes.ClientNoActiveSession)
                return PlayerError.NotSignedIn;
            if (code == Unity.Services.Authentication.AuthenticationErrorCodes.InvalidParameters ||
                code == Unity.Services.Authentication.AuthenticationErrorCodes.ClientInvalidProfile)
                return PlayerError.InvalidInput;
            if (code == Unity.Services.Authentication.AuthenticationErrorCodes.AccountAlreadyLinked ||
                code == Unity.Services.Authentication.AuthenticationErrorCodes.AccountLinkLimitExceeded)
                return PlayerError.Conflict;
            if (code == Unity.Services.Authentication.AuthenticationErrorCodes.ClientInvalidUserState)
                return PlayerError.InvalidInput;
            return ServiceErrorCodes.ToPlayerError(code);
        }
#endif
    }
}
