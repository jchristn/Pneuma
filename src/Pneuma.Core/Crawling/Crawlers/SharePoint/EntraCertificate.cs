namespace Pneuma.Core.Crawling.Crawlers.SharePoint
{
    using System;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Text.RegularExpressions;
    using Pneuma.Core.Serialization;

    /// <summary>Reads an application's certificate and signs the client assertions Microsoft Entra ID accepts in place of a secret.</summary>
    public static class EntraCertificate
    {
        #region Private-Members

        private const int _ValidMinutes = 5;

        #endregion

        #region Public-Methods

        /// <summary>
        /// Load a certificate with its private key from PEM text (line breaks lost in a form field are restored) or a
        /// base64-encoded PFX.
        /// </summary>
        /// <param name="material">The PEM text or base64 PFX.</param>
        /// <param name="password">Password of the private key, or null.</param>
        /// <returns>The certificate; the caller disposes it.</returns>
        /// <exception cref="ArgumentException">Thrown when the text is not a certificate with an RSA private key. The message never includes the text.</exception>
        public static X509Certificate2 Load(string? material, string? password)
        {
            if (String.IsNullOrWhiteSpace(material)) throw new ArgumentException("The certificate is empty.");
            X509Certificate2 certificate;
            try
            {
                if (material!.Contains("-----BEGIN", StringComparison.Ordinal))
                {
                    string pem = Regex.Replace(material, "-----BEGIN ([A-Z0-9 ]+)-----(.*?)-----END \\1-----", m =>
                        "\n-----BEGIN " + m.Groups[1].Value + "-----\n" + Regex.Replace(m.Groups[2].Value, "\\s+", String.Empty) + "\n-----END " + m.Groups[1].Value + "-----\n", RegexOptions.Singleline);
                    certificate = pem.Contains("ENCRYPTED PRIVATE KEY", StringComparison.Ordinal)
                        ? X509Certificate2.CreateFromEncryptedPem(pem, pem, password)
                        : X509Certificate2.CreateFromPem(pem, pem);
                }
                else
                {
                    byte[] pfx = Convert.FromBase64String(Regex.Replace(material, "\\s+", String.Empty));
#if NET9_0_OR_GREATER
                    certificate = X509CertificateLoader.LoadPkcs12(pfx, password);
#else
                    certificate = new X509Certificate2(pfx, password);
#endif
                }
            }
            catch (Exception e) when (e is CryptographicException || e is FormatException || e is ArgumentException)
            {
                throw new ArgumentException("The certificate could not be read. Supply PEM text with the certificate and its private key, or a base64-encoded PFX, and its password if it has one.");
            }

            using (RSA? key = certificate.GetRSAPrivateKey())
            {
                if (key != null) return certificate;
            }
            certificate.Dispose();
            throw new ArgumentException("The certificate has no RSA private key.");
        }

        /// <summary>Sign a client assertion.</summary>
        /// <param name="certificate">The certificate with its private key.</param>
        /// <param name="clientId">The application's client id.</param>
        /// <param name="tokenUrl">The token endpoint the assertion is for.</param>
        /// <param name="nowUtc">The current time.</param>
        /// <returns>The signed JWT.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="certificate"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the certificate has no RSA private key.</exception>
        public static string SignAssertion(X509Certificate2 certificate, string clientId, string tokenUrl, DateTime nowUtc)
        {
            if (certificate == null) throw new ArgumentNullException(nameof(certificate));
            long now = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)).ToUnixTimeSeconds();
            EntraAssertionHeader header = new EntraAssertionHeader { Thumbprint = Base64Url(SHA256.HashData(certificate.RawData)) };
            EntraAssertionClaims claims = new EntraAssertionClaims
            {
                Audience = tokenUrl,
                Issuer = clientId,
                Subject = clientId,
                Id = Guid.NewGuid().ToString(),
                NotBefore = now,
                IssuedAt = now,
                Expires = now + (_ValidMinutes * 60)
            };
            string unsigned = Base64Url(Encoding.UTF8.GetBytes(Json.Serialize(header))) + "." + Base64Url(Encoding.UTF8.GetBytes(Json.Serialize(claims)));
            using (RSA? key = certificate.GetRSAPrivateKey())
            {
                if (key == null) throw new ArgumentException("The certificate has no RSA private key.");
                return unsigned + "." + Base64Url(key.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
            }
        }

        #endregion

        #region Private-Methods

        private static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        #endregion
    }
}
