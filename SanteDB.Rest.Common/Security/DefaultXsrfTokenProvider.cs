using Newtonsoft.Json.Bson;
using SanteDB.Core.Diagnostics;
using SanteDB.Core.i18n;
using SanteDB.Core.Services;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SanteDB.Rest.Common.Security
{
    /// <summary>
    /// Default memory based token provider
    /// </summary>
    public class DefaultXsrfTokenProvider : IXsrfTokenProvider
    {
        private readonly Tracer m_tracer = Tracer.GetTracer(typeof(DefaultXsrfTokenProvider));
        // Issued xsrf tokens
        private readonly ConcurrentDictionary<Guid, DefaultXsrfToken> m_issuedXsrfTokens = new ConcurrentDictionary<Guid, DefaultXsrfToken>();
        private readonly IThreadPoolService m_threadPool;

        // Validation calls performed - the XSRF dictionary will be trimmed whenever this counter reaches 1_000
        private long m_validationCalls = 0;

        /// <summary>
        /// Max validation calls
        /// </summary>
        private const int MAX_VALIDATION_CALLS_BEFORE_TRIM = 1_000;

        /// <summary>
        /// Max lifetime of an XSRF token before it is considered "invalid"
        /// </summary>
        private const long MAX_IDLE_TIME_XSRF_TOKEN = 10 * TimeSpan.TicksPerMinute;

        /// <summary>
        /// DI Ctor
        /// </summary>
        public DefaultXsrfTokenProvider(IThreadPoolService threadPoolService)
        {
            this.m_threadPool = threadPoolService;
        }

        /// <summary>
        /// Default XSRF tokens
        /// </summary>
        private class DefaultXsrfToken : IXsrfToken
        {

            private readonly byte[] m_xsrfTokenBytes;
            private long m_lastValidation; 

            public DefaultXsrfToken()
            {
                this.TokenId = Guid.NewGuid();
                this.m_xsrfTokenBytes = new byte[32];
                RNGCryptoServiceProvider.Create().GetBytes(this.m_xsrfTokenBytes);
                // Public part of the key is first 128 bits XOR last 128 bits
                var tokenBytes = this.TokenId.ToByteArray();
                this.Public = tokenBytes.Concat(this.m_xsrfTokenBytes.Take(16).Select((b, i) => (byte)(b ^ this.m_xsrfTokenBytes[i + 16]))).ToArray();
                // Private part of the key is the last 128 bits
                this.Private = tokenBytes.Concat(this.m_xsrfTokenBytes.Skip(16)).ToArray();
                this.m_lastValidation = DateTimeOffset.Now.Ticks;
            }

            /// <inheritdoc/>
            public Guid TokenId { get; }

            /// <inheritdoc/>
            public byte[] Private { get; }

            /// <inheritdoc/>
            public byte[] Public { get; }

            /// <summary>
            /// Last time the XSRF token was used/validated
            /// </summary>
            internal long LastValidation => this.m_lastValidation;

            /// <summary>
            /// Validate that the passed up XSRF token is valid 
            /// </summary>
            /// <param name="publicBytes">The public bytes sent in the HTTP header for XSRF</param>
            /// <param name="privateBytes">The private bytes sent in the HTTP only cookie</param>
            /// <returns>True if the public bytes and private bytes match the expected value</returns>
            internal bool IsValid(byte[] publicBytes, byte[] privateBytes)
            {
                if (publicBytes == null)
                {
                    throw new ArgumentNullException(nameof(publicBytes));
                }
                else if (privateBytes == null)
                {
                    throw new ArgumentNullException(nameof(privateBytes));
                }
                else if (publicBytes.Length != 32)
                {
                    throw new ArgumentException(nameof(publicBytes));
                }
                else if (privateBytes.Length != 32)
                {
                    throw new ArgumentException(nameof(privateBytes));
                }
                else if(new Guid(privateBytes.Take(16).ToArray()) != this.TokenId ||
                    new Guid(publicBytes.Take(16).ToArray()) != this.TokenId)
                {
                    throw new ArgumentOutOfRangeException(String.Format(ErrorMessages.ASSERTION_MISMATCH, this.TokenId, null));
                }

                var check = new byte[32];
                Array.Copy(privateBytes, 16, check, 16, 16);
                Array.Copy(publicBytes.Skip(16).Select((b, i) => (byte)(b ^ privateBytes[i + 16])).ToArray(), 0, check, 0, 16);
                Interlocked.Exchange(ref this.m_lastValidation, DateTimeOffset.Now.Ticks);
                return check.SequenceEqual(this.m_xsrfTokenBytes);
            }
        }

        /// <summary>
        /// Trim all tokens 
        /// </summary>
        private void TrimTokens()
        {
            var cutoff = DateTimeOffset.Now.Ticks - MAX_IDLE_TIME_XSRF_TOKEN;
            var keysToRemove = this.m_issuedXsrfTokens.Where(o => o.Value.LastValidation < cutoff).Select(o => o.Key).ToArray();
            foreach (var kr in keysToRemove)
            {
                this.m_issuedXsrfTokens.TryRemove(kr, out _);
            }
        }

        /// <inheritdoc/>
        public IXsrfToken CreateXsrfToken()
        {
            var token = new DefaultXsrfToken();
            this.m_issuedXsrfTokens.TryAdd(token.TokenId, token);
            return token;
        }

        /// <inhseritdoc/>
        public bool TryGetXsrfToken(byte[] privateBytes, out IXsrfToken token)
        {
            if(privateBytes == null)
            {
                throw new ArgumentNullException(nameof(privateBytes));
            }
            else if (privateBytes.Length != 32)
            {
                throw new ArgumentOutOfRangeException(nameof(privateBytes));
            }

            var tokenId = new Guid(privateBytes.Take(16).ToArray());
            if(this.m_issuedXsrfTokens.TryGetValue(tokenId, out var xsrftoken))
            {
                token = xsrftoken;
                return true;
            }
            token = null;
            return false;
        }

        /// <inheritdoc/>
        public bool TryValidateXsrfToken(byte[] publicBytes, byte[] privateBytes)
        {
            if(publicBytes == null)
            {
                throw new ArgumentNullException(nameof(publicBytes));
            }
            else if(privateBytes == null)
            {
                throw new ArgumentNullException(nameof(privateBytes));
            }

            Guid publicTokenId = new Guid(publicBytes.Take(16).ToArray()),
                privateTokenId = new Guid(privateBytes.Take(16).ToArray());

            if(publicTokenId != privateTokenId)
            {
                throw new InvalidOperationException(String.Format(ErrorMessages.ASSERTION_MISMATCH, publicTokenId, privateTokenId));
            } 
            else if (this.m_issuedXsrfTokens.TryGetValue(publicTokenId, out var xsrf))
            {
                if (Interlocked.Increment(ref this.m_validationCalls) % MAX_IDLE_TIME_XSRF_TOKEN == 0)
                {
                    this.m_threadPool.QueueUserWorkItem(o => this.TrimTokens());
                }
                return xsrf.IsValid(publicBytes, privateBytes);
            }
            else
            {
                throw new InvalidOperationException(String.Format(ErrorMessages.ASSERTION_MISMATCH, "XSRF", "NIL"));
            }

        }
    }
}
