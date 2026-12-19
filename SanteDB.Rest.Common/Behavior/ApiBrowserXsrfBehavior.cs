using RestSrvr;
using RestSrvr.Exceptions;
using RestSrvr.Message;
using SanteDB.Core;
using SanteDB.Rest.Common.Security;
using System;
using System.Collections.Generic;
using System.Text;

namespace SanteDB.Rest.Common.Behavior
{
    /// <summary>
    /// Cross-site scripting behavior - appended to each request to prevent XSRF requests against the API
    /// </summary>
    public class ApiBrowserXsrfBehavior : IServiceBehavior, IServicePolicy
    {

        // Transient key provider
        private readonly IXsrfTokenProvider m_xsrfTokenProvider;

        /// <summary>
        /// DI ctor
        /// </summary>
        public ApiBrowserXsrfBehavior()
        {
            this.m_xsrfTokenProvider = ApplicationServiceContext.Current.GetService<IXsrfTokenProvider>();
        }

        /// <inheritdoc/>
        public void Apply(RestRequestMessage request)
        {
            // Ensure that the browser has a valid key
            var xsrfCookie = request.Cookies["_xsrf"];
            var xsrfHeader = request.Headers[ExtendedHttpHeaderNames.XsrfTokenHeader];
            if (xsrfCookie == null || String.IsNullOrEmpty(xsrfHeader))
            {
                throw new FaultException(System.Net.HttpStatusCode.BadRequest, "XSRF Token Missing");
            }

            // Parse the values and validate
            var publicBytes = xsrfHeader.ParseBase64UrlEncode();
            var privateBytes = xsrfCookie.Value.ParseBase64UrlEncode();

            if(!this.m_xsrfTokenProvider.TryValidateXsrfToken(publicBytes, privateBytes))
            {
                throw new FaultException(System.Net.HttpStatusCode.BadRequest, "XSRF Validation Failure");
            }

        }

        /// <inheritdoc/>
        public void ApplyServiceBehavior(RestService service, ServiceDispatcher dispatcher)
        {
            dispatcher.AddServiceDispatcherPolicy(this);
        }
    }
}
