using System;
using System.Threading.Tasks;
using UnityEngine;

namespace PlayerKit
{
    public enum PlayerAccountState
    {
        /// <summary>Nothing started yet.</summary>
        NotStarted = 0,
        /// <summary>Starting Unity Gaming Services.</summary>
        Initializing,
        SigningIn,
        SignedIn,
        /// <summary>Signed out by the game (<see cref="PlayerAccount.SignOut"/>).</summary>
        SignedOut,
        /// <summary>The last sign-in failed. <see cref="PlayerAccount.LastError"/> says why.</summary>
        Failed,
        /// <summary>The Authentication package is not installed.</summary>
        Unavailable,
    }

    /// <summary>
    /// Signs the player in to Unity Gaming Services. With Sign In On Start (the default) this happens by itself
    /// when the game starts; Unity keeps the session on the device, so the same player comes back every launch.
    /// </summary>
    public static class PlayerAccount
    {
        public static PlayerAccountState State { get; private set; }
        /// <summary>Why the last sign-in failed. Null when it didn't.</summary>
        public static PlayerResult LastError { get; private set; }

        /// <summary>Raised on the main thread when the player is signed in.</summary>
        public static event Action SignedIn;
        public static event Action SignedOut;
        public static event Action<PlayerResult> SignInFailed;
        /// <summary>Raised with the new name (with its "#1234" suffix) after <see cref="SetPlayerNameAsync"/>.</summary>
#pragma warning disable CS0414 // used only when the Authentication package is installed
        public static event Action<string> PlayerNameChanged;
#pragma warning restore CS0414

        /// <summary>
        /// Signs in another way instead of anonymously, for example with Google Play Games or Apple:
        /// <c>PlayerAccount.CustomSignIn = () =&gt; AuthenticationService.Instance.SignInWithGooglePlayGamesAsync(code);</c>
        /// It runs after Unity Gaming Services has started. Leave null for anonymous sign-in.
        /// </summary>
        public static Func<Task> CustomSignIn { get; set; }

        private static Task<PlayerResult> _initTask;
        private static Task<PlayerResult> _signInTask;
        private static int _retryAttempt;
        private static double _retryAt = double.NaN;
#pragma warning disable CS0414
        private static bool _eventsHooked;
#pragma warning restore CS0414
        private static string _cachedName;

        // ── State ──────────────────────────────────────────────────────────────
        /// <summary>True when the Unity Authentication package is installed.</summary>
        public static bool IsAvailable
        {
            get
            {
#if PLAYERKIT_AUTH
                return true;
#else
                return false;
#endif
            }
        }

        public static bool IsInitialized
        {
            get
            {
#if PLAYERKIT_CORE
                return Unity.Services.Core.UnityServices.State == Unity.Services.Core.ServicesInitializationState.Initialized;
#else
                return false;
#endif
            }
        }

        public static bool IsSignedIn
        {
            get
            {
#if PLAYERKIT_AUTH
                return IsInitialized && Unity.Services.Authentication.AuthenticationService.Instance.IsSignedIn;
#else
                return false;
#endif
            }
        }

        /// <summary>The Unity player ID, or null when not signed in.</summary>
        public static string PlayerId
        {
            get
            {
#if PLAYERKIT_AUTH
                return IsSignedIn ? Unity.Services.Authentication.AuthenticationService.Instance.PlayerId : null;
#else
                return null;
#endif
            }
        }

        /// <summary>The player name with its "#1234" suffix, once known. Null otherwise.</summary>
        public static string PlayerName
        {
            get
            {
#if PLAYERKIT_AUTH
                if (IsSignedIn)
                {
                    var name = Unity.Services.Authentication.AuthenticationService.Instance.PlayerName;
                    if (!string.IsNullOrEmpty(name)) return name;
                }
#endif
                return _cachedName;
            }
        }

        /// <summary>The player name without the "#1234" suffix, or null.</summary>
        public static string DisplayName => PlayerName == null ? null : PlayerNames.WithoutSuffix(PlayerName);

        /// <summary>True when Unity has a saved session on this device, so sign-in returns the same player.</summary>
        public static bool HasSavedSession
        {
            get
            {
#if PLAYERKIT_AUTH
                return IsInitialized && Unity.Services.Authentication.AuthenticationService.Instance.SessionTokenExists;
#else
                return false;
#endif
            }
        }

        // ── Start ──────────────────────────────────────────────────────────────
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            State = PlayerAccountState.NotStarted;
            LastError = null;
            SignedIn = null;
            SignedOut = null;
            SignInFailed = null;
            PlayerNameChanged = null;
            CustomSignIn = null;
            _initTask = null;
            _signInTask = null;
            _retryAttempt = 0;
            _retryAt = double.NaN;
            _eventsHooked = false;
            _cachedName = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            PlayerKitLoop.Tick -= OnTick;
            PlayerKitLoop.Tick += OnTick;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            if (!PlayerKitSettings.Instance.signInOnStart) return;
            _ = SignInAsync();
        }

        private static void OnTick()
        {
            if (double.IsNaN(_retryAt) || PlayerKitLoop.Now < _retryAt) return;
            _retryAt = double.NaN;
            PlayerKitSettings.Log("Retrying sign-in.");
            _ = SignInAsync();
        }

        /// <summary>Starts Unity Gaming Services. Safe to call more than once; the game may also have started them.</summary>
        public static Task<PlayerResult> InitializeAsync()
        {
            if (_initTask != null && (!_initTask.IsCompleted || _initTask.Result.Success)) return _initTask;
            return _initTask = RunInitialize();
        }

        private static async Task<PlayerResult> RunInitialize()
        {
#if PLAYERKIT_CORE && PLAYERKIT_AUTH
            try
            {
                if (Unity.Services.Core.UnityServices.State == Unity.Services.Core.ServicesInitializationState.Uninitialized)
                {
                    State = PlayerAccountState.Initializing;
                    var environment = PlayerKitSettings.Instance.environmentName;
                    if (string.IsNullOrWhiteSpace(environment))
                    {
                        await Unity.Services.Core.UnityServices.InitializeAsync();
                    }
                    else
                    {
                        var options = new Unity.Services.Core.InitializationOptions();
                        Unity.Services.Core.Environments.EnvironmentsOptionsExtensions.SetEnvironmentName(options, environment.Trim());
                        await Unity.Services.Core.UnityServices.InitializeAsync(options);
                    }
                    PlayerKitSettings.Log("Unity Gaming Services started.");
                }
                else
                {
                    // Started by someone else (for example Unity IAP): wait for it to finish.
                    while (Unity.Services.Core.UnityServices.State == Unity.Services.Core.ServicesInitializationState.Initializing)
                        await Task.Yield();
                }
                HookEvents();
                return PlayerResult.Ok();
            }
            catch (Exception e)
            {
                return ServiceErrors.FromException(e, "Starting Unity Gaming Services");
            }
#else
            await Task.CompletedTask;
            State = PlayerAccountState.Unavailable;
            return PlayerResult.Fail(PlayerError.NotAvailable,
                "Install com.unity.services.authentication (Tools > Player Kit > Setup Window) to sign in.");
#endif
        }

        // ── Sign in / out ──────────────────────────────────────────────────────
        /// <summary>
        /// Signs the player in (anonymously, or with <see cref="CustomSignIn"/>). Returns at once when already signed in;
        /// a call during a sign-in gets the same result.
        /// </summary>
        public static Task<PlayerResult> SignInAsync()
        {
            if (IsSignedIn) return Task.FromResult(PlayerResult.Ok());
            if (_signInTask != null && !_signInTask.IsCompleted) return _signInTask;
            return _signInTask = RunSignIn();
        }

        /// <summary>Callback version of <see cref="SignInAsync"/>. The callback runs on the main thread.</summary>
        public static void SignIn(Action<PlayerResult> onDone = null) => PlayerKitLoop.Forward(SignInAsync(), onDone);

        private static async Task<PlayerResult> RunSignIn()
        {
            _retryAt = double.NaN;
            var init = await InitializeAsync();
            if (!init.Success) return Failed(init);

#if PLAYERKIT_AUTH
            try
            {
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                if (!auth.IsSignedIn)
                {
                    State = PlayerAccountState.SigningIn;
                    if (CustomSignIn != null)
                    {
                        PlayerKitSettings.Log("Signing in with CustomSignIn.");
                        await CustomSignIn();
                    }
                    else
                    {
                        PlayerKitSettings.Log(auth.SessionTokenExists ? "Signing in with the saved session." : "Signing in anonymously (new player).");
                        await auth.SignInAnonymouslyAsync();
                    }
                }
                if (!auth.IsSignedIn) return Failed(PlayerResult.Fail(PlayerError.Unknown, "Sign-in finished but the player is not signed in."));
                // The SignedIn event handler does the rest; call it here too in case it ran before HookEvents.
                OnSignedIn();
                return PlayerResult.Ok();
            }
            catch (Exception e)
            {
                return Failed(ServiceErrors.FromException(e, "Sign-in"));
            }
#else
            return Failed(PlayerResult.Fail(PlayerError.NotAvailable, "The Authentication package is not installed."));
#endif
        }

        private static PlayerResult Failed(PlayerResult result)
        {
            State = result.Error == PlayerError.NotAvailable ? PlayerAccountState.Unavailable : PlayerAccountState.Failed;
            LastError = result;
            if (PlayerKitSettings.Instance.retrySignIn && result.IsTemporary)
            {
                var wait = result.RetryAfter > 0 ? result.RetryAfter : RetryBackoff.Delay(_retryAttempt++);
                _retryAt = PlayerKitLoop.Now + wait;
                PlayerKitSettings.Log($"Sign-in will be retried in {wait:0} s.");
            }
            var handler = SignInFailed;
            if (handler != null) PlayerKitLoop.Post(() => handler(result));
            return result;
        }

        /// <summary>
        /// Signs the player out. With <paramref name="forgetPlayer"/>, the saved session is removed too, so the next
        /// sign-in creates a new anonymous player (the old one can't be recovered unless it was linked).
        /// </summary>
        public static void SignOut(bool forgetPlayer = false)
        {
            _retryAt = double.NaN;
#if PLAYERKIT_AUTH
            if (!IsInitialized) return;
            try
            {
                PlayerSave.SaveLocalNow();
                Unity.Services.Authentication.AuthenticationService.Instance.SignOut(forgetPlayer);
                State = PlayerAccountState.SignedOut;
            }
            catch (Exception e)
            {
                ServiceErrors.FromException(e, "Sign-out");
            }
#endif
        }

        // ── Player name ────────────────────────────────────────────────────────
        /// <summary>
        /// Sets the name shown on leaderboards. Spaces become '_' and the name is cut to 50 characters;
        /// Unity adds a "#1234" suffix. The result holds the stored name.
        /// </summary>
        public static async Task<PlayerResult<string>> SetPlayerNameAsync(string name)
        {
            var clean = PlayerNames.Sanitize(name);
            if (clean == null) return PlayerResult<string>.Fail(PlayerError.InvalidInput, "The name is empty.");
            var ready = await RequireSignedIn();
            if (!ready.Success) return PlayerResult<string>.From(ready);
#if PLAYERKIT_AUTH
            try
            {
                var stored = await Unity.Services.Authentication.AuthenticationService.Instance.UpdatePlayerNameAsync(clean);
                _cachedName = stored;
                var handler = PlayerNameChanged;
                if (handler != null) PlayerKitLoop.Post(() => handler(stored));
                return PlayerResult<string>.Ok(stored);
            }
            catch (Exception e)
            {
                return ServiceErrors.FromException<string>(e, "Setting the player name");
            }
#else
            return PlayerResult<string>.Fail(PlayerError.NotAvailable, "The Authentication package is not installed.");
#endif
        }

        /// <summary>
        /// Gets the player's name from Unity. With <paramref name="autoGenerate"/>, Unity makes up a random one
        /// when the player has none yet.
        /// </summary>
        public static async Task<PlayerResult<string>> FetchPlayerNameAsync(bool autoGenerate = true)
        {
            var ready = await RequireSignedIn();
            if (!ready.Success) return PlayerResult<string>.From(ready);
#if PLAYERKIT_AUTH
            try
            {
                var name = await Unity.Services.Authentication.AuthenticationService.Instance.GetPlayerNameAsync(autoGenerate);
                _cachedName = name;
                return PlayerResult<string>.Ok(name);
            }
            catch (Exception e)
            {
                return ServiceErrors.FromException<string>(e, "Getting the player name");
            }
#else
            return PlayerResult<string>.Fail(PlayerError.NotAvailable, "The Authentication package is not installed.");
#endif
        }

        // ── Account deletion ───────────────────────────────────────────────────
        /// <summary>
        /// For account deletion requests: deletes the player's Cloud Save data and the save on this device,
        /// then deletes the Unity player account. Afterwards the player is signed out and the next sign-in
        /// creates a new player.
        /// </summary>
        public static async Task<PlayerResult> DeleteAccountAsync()
        {
            var ready = await RequireSignedIn();
            if (!ready.Success) return ready;

            var saveResult = await PlayerSave.DeleteAllAsync(includeCloud: true);
            if (!saveResult.Success && saveResult.Error != PlayerError.NotAvailable && saveResult.Error != PlayerError.NotConfigured)
                return saveResult;
#if PLAYERKIT_AUTH
            try
            {
                await Unity.Services.Authentication.AuthenticationService.Instance.DeleteAccountAsync();
                PlayerLeaderboards.ForgetPlayer();
                _cachedName = null;
                State = PlayerAccountState.SignedOut;
                PlayerKitSettings.Log("Player account deleted.");
                return PlayerResult.Ok();
            }
            catch (Exception e)
            {
                return ServiceErrors.FromException(e, "Deleting the account");
            }
#else
            return PlayerResult.Fail(PlayerError.NotAvailable, "The Authentication package is not installed.");
#endif
        }

        // ── Shared with the other modules ──────────────────────────────────────
        /// <summary>OK when signed in; otherwise a NotAvailable or NotSignedIn failure. Never starts a sign-in.</summary>
        internal static Task<PlayerResult> RequireSignedIn()
        {
            if (!IsAvailable)
                return Task.FromResult(PlayerResult.Fail(PlayerError.NotAvailable, "The Authentication package is not installed."));
            if (!IsSignedIn)
                return Task.FromResult(PlayerResult.Fail(PlayerError.NotSignedIn,
                    State == PlayerAccountState.Failed && LastError != null
                        ? "The player is not signed in (" + LastError.Message + ")."
                        : "The player is not signed in yet."));
            return Task.FromResult(PlayerResult.Ok());
        }

        private static void HookEvents()
        {
#if PLAYERKIT_AUTH
            if (_eventsHooked) return;
            _eventsHooked = true;
            var auth = Unity.Services.Authentication.AuthenticationService.Instance;
            auth.SignedIn -= OnSignedInEvent;
            auth.SignedIn += OnSignedInEvent;
            auth.SignedOut -= OnSignedOutEvent;
            auth.SignedOut += OnSignedOutEvent;
            auth.Expired -= OnExpiredEvent;
            auth.Expired += OnExpiredEvent;
#endif
        }

        private static void OnSignedInEvent() => PlayerKitLoop.Post(OnSignedIn);

        private static void OnSignedOutEvent() => PlayerKitLoop.Post(() =>
        {
            if (State == PlayerAccountState.SignedIn) State = PlayerAccountState.SignedOut;
            PlayerKitSettings.Log("Signed out.");
            SignedOut?.Invoke();
        });

        // The session expired and Unity could not refresh it (usually offline for a long time): sign in again.
        private static void OnExpiredEvent() => PlayerKitLoop.Post(() =>
        {
            PlayerKitSettings.Log("Session expired.");
            State = PlayerAccountState.Failed;
            if (PlayerKitSettings.Instance.retrySignIn) _retryAt = PlayerKitLoop.Now + RetryBackoff.Delay(0);
        });

        private static void OnSignedIn()
        {
            if (State == PlayerAccountState.SignedIn || !IsSignedIn) return;
            State = PlayerAccountState.SignedIn;
            LastError = null;
            _retryAttempt = 0;
            _retryAt = double.NaN;
            PlayerKitSettings.Log("Signed in as " + PlayerId);

            PlayerLeaderboards.OnSignedIn(PlayerId);
            PlayerSave.OnSignedIn();
            SignedIn?.Invoke();
        }
    }
}
