using System;
using System.Collections;
using System.Threading;
using UnityEngine.Networking;

namespace Plafomo.Unity
{
    /// <summary>
    /// ITransport for Unity: drives UnityWebRequest ON THE MAIN THREAD (via
    /// <see cref="MainThreadDispatcher"/>), while <see cref="Send"/> blocks the
    /// calling pump thread until the response arrives or the timeout elapses.
    ///
    /// Network-level failures (connection errors, timeouts) surface as
    /// <see cref="TransportException"/> — the queue retries those with backoff.
    /// HTTP error statuses (401/429/5xx) are returned as normal responses so
    /// the queue can apply its per-status policy.
    /// </summary>
    public sealed class UnityWebRequestTransport : ITransport
    {
        /// <summary>How long Send() waits for the main-thread request before giving up (seconds).</summary>
        public int TimeoutSeconds = 30;

        public TransportResponse Send(TransportRequest request)
        {
            if (request == null) throw new ArgumentNullException("request");

            TransportResponse[] responseSlot = new TransportResponse[1];
            Exception[] errorSlot = new Exception[1];
            using (ManualResetEventSlim done = new ManualResetEventSlim(false))
            {
                MainThreadDispatcher.Enqueue(() =>
                {
                    MainThreadDispatcher driver = MainThreadDispatcher.Instance;
                    driver.StartCoroutine(RunRequest(request, responseSlot, errorSlot, done));
                });

                if (!done.Wait(TimeSpan.FromSeconds(TimeoutSeconds)))
                    throw new TransportException("UnityWebRequest timed out after " + TimeoutSeconds + "s");
            }

            if (errorSlot[0] != null)
                throw new TransportException("Unity request failed: " + errorSlot[0].Message, errorSlot[0]);
            if (responseSlot[0] == null)
                throw new TransportException("Unity request produced no response");
            return responseSlot[0];
        }

        private static IEnumerator RunRequest(TransportRequest request,
                                              TransportResponse[] responseSlot,
                                              Exception[] errorSlot,
                                              ManualResetEventSlim done)
        {
            UnityWebRequest web = null;
            try
            {
                web = new UnityWebRequest(request.Url, string.IsNullOrEmpty(request.Method) ? "POST" : request.Method);
                web.uploadHandler = new UploadHandlerRaw(request.Body ?? new byte[0]);
                web.downloadHandler = new DownloadHandlerBuffer();
                if (request.Headers != null)
                {
                    foreach (System.Collections.Generic.KeyValuePair<string, string> h in request.Headers)
                        web.SetRequestHeader(h.Key, h.Value);
                }

                UnityWebRequestAsyncOperation op = web.SendWebRequest();
                while (!op.isDone)
                    yield return null;

                // Success AND ProtocolError (server answered with an HTTP error status)
                // both carry a usable responseCode/body; connection-level failures do not.
                if (web.result == UnityWebRequest.Result.Success ||
                    web.result == UnityWebRequest.Result.ProtocolError)
                {
                    responseSlot[0] = new TransportResponse
                    {
                        StatusCode = (int)web.responseCode,
                        BodyBytes = (web.downloadHandler != null && web.downloadHandler.data != null)
                            ? web.downloadHandler.data
                            : new byte[0]
                    };
                }
                else
                {
                    errorSlot[0] = new Exception(web.result + ": " + web.error);
                }
            }
            catch (Exception e)
            {
                errorSlot[0] = e;
            }
            finally
            {
                if (web != null) web.Dispose();
                try { done.Set(); }
                catch (ObjectDisposedException) { /* Send() already timed out */ }
            }
        }
    }
}
