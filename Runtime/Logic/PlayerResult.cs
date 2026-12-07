using System;

namespace PlayerKit
{
    /// <summary>Why a Player Kit call did not succeed.</summary>
    public enum PlayerError
    {
        /// <summary>The call succeeded.</summary>
        None = 0,
        /// <summary>The Unity Gaming Services package this call needs is not installed.</summary>
        NotAvailable,
        /// <summary>Turned off in the settings, or a leaderboard key is not set up.</summary>
        NotConfigured,
        /// <summary>The player is not signed in yet.</summary>
        NotSignedIn,
        /// <summary>No internet connection, or the request timed out.</summary>
        Offline,
        /// <summary>Too many requests. Wait <see cref="PlayerResult.RetryAfter"/> seconds.</summary>
        RateLimited,
        /// <summary>Nothing was found, for example the player has no score on that leaderboard yet.</summary>
        NotFound,
        /// <summary>A key, name or score was not accepted.</summary>
        InvalidInput,
        /// <summary>The session is not valid, or the project is not allowed to make this call.</summary>
        Unauthorized,
        /// <summary>Someone else changed the data first (a write lock did not match).</summary>
        Conflict,
        /// <summary>The service is down or returned an error.</summary>
        ServiceError,
        /// <summary>Anything else. <see cref="PlayerResult.Message"/> says what happened.</summary>
        Unknown,
    }

    /// <summary>
    /// The outcome of a Player Kit call. Calls never throw into game code: they return this instead.
    /// </summary>
    public class PlayerResult
    {
        public bool Success { get; }
        public PlayerError Error { get; }
        public string Message { get; }
        /// <summary>Seconds to wait before trying again, when <see cref="Error"/> is RateLimited. Otherwise 0.</summary>
        public float RetryAfter { get; }

        protected PlayerResult(bool success, PlayerError error, string message, float retryAfter)
        {
            Success    = success;
            Error      = success ? PlayerError.None : error;
            Message    = message ?? "";
            RetryAfter = retryAfter < 0 ? 0 : retryAfter;
        }

        private static readonly PlayerResult OkResult = new PlayerResult(true, PlayerError.None, "", 0);

        public static PlayerResult Ok() => OkResult;

        public static PlayerResult Fail(PlayerError error, string message, float retryAfter = 0) =>
            new PlayerResult(false, error == PlayerError.None ? PlayerError.Unknown : error, message, retryAfter);

        /// <summary>True when trying again later may work (offline, rate limited, service down).</summary>
        public bool IsTemporary =>
            Error == PlayerError.Offline || Error == PlayerError.RateLimited || Error == PlayerError.ServiceError;

        public override string ToString() =>
            Success ? "OK" : RetryAfter > 0 ? $"{Error}: {Message} (retry after {RetryAfter:0.#}s)" : $"{Error}: {Message}";
    }

    /// <summary>A <see cref="PlayerResult"/> that carries a value when it succeeds.</summary>
    public sealed class PlayerResult<T> : PlayerResult
    {
        /// <summary>The value on success; default otherwise.</summary>
        public T Value { get; }

        private PlayerResult(bool success, PlayerError error, string message, float retryAfter, T value)
            : base(success, error, message, retryAfter)
        {
            Value = value;
        }

        public static PlayerResult<T> Ok(T value) => new PlayerResult<T>(true, PlayerError.None, "", 0, value);

        public new static PlayerResult<T> Fail(PlayerError error, string message, float retryAfter = 0) =>
            new PlayerResult<T>(false, error == PlayerError.None ? PlayerError.Unknown : error, message, retryAfter, default);

        /// <summary>Copies the failure of another result.</summary>
        public static PlayerResult<T> From(PlayerResult failure)
        {
            if (failure == null) throw new ArgumentNullException(nameof(failure));
            return Fail(failure.Error, failure.Message, failure.RetryAfter);
        }
    }

    /// <summary>
    /// Maps the error codes shared by every Unity Gaming Services package
    /// (<c>Unity.Services.Core.CommonErrorCodes</c>, checked against Core 1.19.0) to <see cref="PlayerError"/>.
    /// </summary>
    public static class ServiceErrorCodes
    {
        public const int Unknown                   = 0;
        public const int TransportError            = 1;
        public const int Timeout                   = 2;
        public const int ServiceUnavailable        = 3;
        public const int ApiMissing                = 4;
        public const int RequestRejected           = 5;
        public const int TooManyRequests           = 50;
        public const int InvalidToken              = 51;
        public const int TokenExpired              = 52;
        public const int Forbidden                 = 53;
        public const int NotFound                  = 54;
        public const int InvalidRequest            = 55;
        public const int ProjectPolicyAccessDenied = 56;
        public const int PlayerPolicyAccessDenied  = 57;
        public const int Conflict                  = 58;

        public static PlayerError ToPlayerError(int code)
        {
            switch (code)
            {
                case TransportError:
                case Timeout:                   return PlayerError.Offline;
                case ServiceUnavailable:
                case ApiMissing:                return PlayerError.ServiceError;
                case TooManyRequests:           return PlayerError.RateLimited;
                case InvalidToken:
                case TokenExpired:
                case Forbidden:
                case ProjectPolicyAccessDenied:
                case PlayerPolicyAccessDenied:  return PlayerError.Unauthorized;
                case NotFound:                  return PlayerError.NotFound;
                case InvalidRequest:
                case RequestRejected:           return PlayerError.InvalidInput;
                case Conflict:                  return PlayerError.Conflict;
                default:                        return PlayerError.Unknown;
            }
        }
    }
}
