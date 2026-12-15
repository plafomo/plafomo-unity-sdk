using System;
using System.Collections.Generic;
using System.Text;

namespace Plafomo
{
    /// <summary>A single HTTP request prepared by the SDK.</summary>
    public sealed class TransportRequest
    {
        public string Method = "POST";
        public string Url;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.Ordinal);
        public byte[] Body;
    }

    /// <summary>The HTTP-level result of a request.</summary>
    public sealed class TransportResponse
    {
        /// <summary>HTTP status code. 0 means "no HTTP response" (transport-level failure).</summary>
        public int StatusCode;

        public byte[] BodyBytes;

        public string BodyText
        {
            get
            {
                if (BodyBytes == null || BodyBytes.Length == 0) return "";
                try
                {
                    return Encoding.UTF8.GetString(BodyBytes);
                }
                catch
                {
                    return "";
                }
            }
        }

        public static TransportResponse Of(int statusCode, string body)
        {
            return new TransportResponse
            {
                StatusCode = statusCode,
                BodyBytes = body == null ? new byte[0] : Encoding.UTF8.GetBytes(body)
            };
        }
    }

    /// <summary>
    /// Thrown by transports on network-level failures (DNS, connect, TLS,
    /// timeout). The queue treats it like a 5xx: exponential backoff, keep items.
    /// </summary>
    public class TransportException : Exception
    {
        public TransportException(string message) : base(message) { }
        public TransportException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// The ONLY IO seam of Plafomo.Core: send a request, get the HTTP response.
    /// Implementations: UnityWebRequestTransport (Unity adapter), fake
    /// transports in tests. Network failures should throw TransportException.
    /// </summary>
    public interface ITransport
    {
        TransportResponse Send(TransportRequest request);
    }
}
