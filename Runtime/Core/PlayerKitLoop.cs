using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.LowLevel;

namespace PlayerKit
{
    /// <summary>
    /// Runs the kit's per-frame work and main-thread callbacks from Unity's player loop,
    /// so the kit needs no GameObject in any scene.
    /// </summary>
    internal static class PlayerKitLoop
    {
        private struct PlayerKitUpdate { }

        private static readonly Queue<Action> Queue = new Queue<Action>();
        private static int _mainThreadId = -1;

        /// <summary>Called once per frame on the main thread while the game is playing.</summary>
        internal static event Action Tick;
        /// <summary>The app went to the background (false) or came back (true).</summary>
        internal static event Action<bool> FocusChanged;
        internal static event Action Quitting;

        // Before the player loop starts (Edit Mode tests), the calling thread counts as the main thread.
        internal static bool IsMainThread => _mainThreadId < 0 || Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        /// <summary>Seconds since startup, from a clock that keeps running in the background.</summary>
        internal static double Now => Time.realtimeSinceStartupAsDouble;

        internal static long UnixMillisNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            lock (Queue) Queue.Clear();
            Tick = null;
            FocusChanged = null;
            Quitting = null;

            Application.focusChanged -= OnFocusChanged;
            Application.focusChanged += OnFocusChanged;
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;

            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (AddToUpdate(ref loop)) PlayerLoop.SetPlayerLoop(loop);
        }

        // Puts the kit's system at the end of the Update phase, replacing any copy from an earlier play session.
        private static bool AddToUpdate(ref PlayerLoopSystem loop)
        {
            if (loop.subSystemList == null) return false;
            for (var i = 0; i < loop.subSystemList.Length; i++)
            {
                if (loop.subSystemList[i].type != typeof(UnityEngine.PlayerLoop.Update)) continue;
                var update = loop.subSystemList[i];
                var systems = new List<PlayerLoopSystem>(update.subSystemList ?? Array.Empty<PlayerLoopSystem>());
                systems.RemoveAll(s => s.type == typeof(PlayerKitUpdate));
                systems.Add(new PlayerLoopSystem { type = typeof(PlayerKitUpdate), updateDelegate = Update });
                update.subSystemList = systems.ToArray();
                loop.subSystemList[i] = update;
                return true;
            }
            return false;
        }

        private static void Update()
        {
            if (!Application.isPlaying) return;
            while (true)
            {
                Action action;
                lock (Queue)
                {
                    if (Queue.Count == 0) break;
                    action = Queue.Dequeue();
                }
                SafeInvoke(action);
            }
            var tick = Tick;
            if (tick == null) return;
            foreach (Action handler in tick.GetInvocationList()) SafeInvoke(handler);
        }

        private static void OnFocusChanged(bool focused) => SafeInvoke(() => FocusChanged?.Invoke(focused));

        private static void OnQuitting() => SafeInvoke(() => Quitting?.Invoke());

        /// <summary>Runs the action on the main thread: now when already on it, otherwise next frame.</summary>
        internal static void Post(Action action)
        {
            if (action == null) return;
            if (IsMainThread) { SafeInvoke(action); return; }
            lock (Queue) Queue.Enqueue(action);
        }

        /// <summary>Calls the game's callback on the main thread. Exceptions in it are logged, never thrown into the kit.</summary>
        internal static void Callback<T>(Action<T> callback, T value)
        {
            if (callback != null) Post(() => callback(value));
        }

        /// <summary>Awaits a task and hands its result to a callback on the main thread.</summary>
        internal static async void Forward<T>(Task<T> task, Action<T> callback)
        {
            T result;
            try { result = await task; }
            catch (Exception e)
            {
                Debug.LogException(e);
                return;
            }
            Callback(callback, result);
        }

        internal static void SafeInvoke(Action action)
        {
            try { action(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
