using System;
using System.Collections.Generic;
using System.Security.Principal;
using System.Text;

namespace SanteDB.Rest.Common.Security
{

    /// <summary>
    /// XSRF token metadata
    /// </summary>
    public interface IXsrfToken
    {

        /// <summary>
        /// Gets the private part of the token (to be disclosed in a cookie)
        /// </summary>
        byte[] Private { get; }

        /// <summary>
        /// Gets the public part of the token (to be disclosed on web pages)
        /// </summary>
        byte[] Public { get; }

    }

    /// <summary>
    /// A token provider for XSRF tokens
    /// </summary>
    public interface IXsrfTokenProvider
    {

        /// <summary>
        /// Try to create an XSRF token 
        /// </summary>
        /// <returns>True if the token was created</returns>
        IXsrfToken CreateXsrfToken();

        /// <summary>
        /// Get the XSRF token from the private bytes provided
        /// </summary>
        /// <param name="privateBytes">The private bytes of the token</param>
        /// <param name="xsrfToken">The token to fetch</param>
        /// <returns>The fetched XSRF token</returns>
        bool TryGetXsrfToken(byte[] privateBytes, out IXsrfToken xsrfToken);

        /// <summary>
        /// Attempt to validate the token provided by the client 
        /// </summary>
        /// <param name="publicBytes">The public bytes</param>
        /// <param name="privateBytes">The private bytes</param>
        /// <returns>True if the XSRF token is valid</returns>
        bool TryValidateXsrfToken(byte[] publicBytes, byte[] privateBytes);

    }
}
