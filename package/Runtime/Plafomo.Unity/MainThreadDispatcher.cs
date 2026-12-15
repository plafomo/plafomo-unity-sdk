using System;
using System.Collections.Concurrent;
using UnityEngine;

namespace Plafomo.Unity
{
    /// <summary>
    /// Hidden MonoBehaviour that executes queued actions on Unity's main thread.
    /// UnityWebRequest must be driven from the main thread, while the SDK's
    /// pump runs on a background thread — the transport hops work through here.
    /// Created automatically by <see cref="PlafomoSDK.Initialize"/>.
    /// </summary>
    public class MainThreadDispatcher : MonoBehaviour
    {
        private static readonly ConcurrentQueue<Action> Queue = new ConcurrentQueue<Action>();
        private static MainThreadDispatcher _instance;

        /// <summary>Queues an action to run on the main thread (safe from any thread).</summary>
        public static void Enqueue(Action action)
        {
            if (action == null) return;
            Queue.Enqueue(action);
        }

        /// <summary>The dispatcher GameObject (created + DontDestroyOnLoad on first use, main thread only).</summary>
        public static MainThreadDispatcher Instance
        {
            get
            {
                if (_instance == null)
                {
                    GameObject go = new GameObject("Plafomo.MainThreadDispatcher");
                    _instance = go.AddComponent<MainThreadDispatcher>();
                    DontDestroyOnLoad(go);
                }
                return _instance;
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        private void Update()
        {
            Action action;
            while (Queue.TryDequeue(out action))
            {
                try { action(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }
    }
}
