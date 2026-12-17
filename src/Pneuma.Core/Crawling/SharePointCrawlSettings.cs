namespace Pneuma.Core.Crawling
{
    using System.Collections.Generic;

    /// <summary>Settings for a SharePoint Online crawl plan: the document libraries of one or more sites, read through Microsoft Graph.</summary>
    public class SharePointCrawlSettings
    {
        #region Public-Members

        /// <summary>Microsoft Entra tenant id.</summary>
        [CrawlSetting("Tenant ID", "Microsoft Entra directory (tenant) ID, or a verified domain such as contoso.onmicrosoft.com.", Required = true)]
        public string TenantId { get; set; } = string.Empty;

        /// <summary>Application (client) id.</summary>
        [CrawlSetting("Client ID", "Application (client) ID of the app registration. It needs the Microsoft Graph application permission Sites.Selected with read access granted to each site, or Sites.Read.All, with admin consent.", Required = true)]
        public string ClientId { get; set; } = string.Empty;

        /// <summary>How the application signs in: ClientSecret or Certificate.</summary>
        [CrawlSetting("Authentication", "How the application signs in.", Options = new[] { "ClientSecret", "Certificate" })]
        public string Authentication { get; set; } = "ClientSecret";

        /// <summary>Client secret. Secret.</summary>
        [CrawlSetting("Client secret", "Client secret value, for client secret sign-in. Stored encrypted and never returned.", Secret = true)]
        public string? ClientSecret { get; set; } = null;

        /// <summary>Certificate with its private key. Secret.</summary>
        [CrawlSetting("Certificate", "Certificate with its RSA private key, for certificate sign-in: PEM text (certificate and private key), or a base64-encoded PFX file. Stored encrypted and never returned.", Secret = true, Multiline = true)]
        public string? Certificate { get; set; } = null;

        /// <summary>Password of the certificate's private key. Secret.</summary>
        [CrawlSetting("Certificate password", "Password protecting the certificate's private key, if any. Stored encrypted and never returned.", Secret = true)]
        public string? CertificatePassword { get; set; } = null;

        /// <summary>Site URLs or site ids.</summary>
        [CrawlSetting("Sites", "Sites to crawl, one per line: a site URL (https://contoso.sharepoint.com/sites/policies) or a Microsoft Graph site ID.", Required = true)]
        public List<string> Sites { get; set; } = new List<string>();

        /// <summary>Library names or drive ids; empty for every library.</summary>
        [CrawlSetting("Libraries", "Document libraries to crawl, one per line, by name (Documents) or drive ID. Leave empty for every library in the sites.")]
        public List<string> Drives { get; set; } = new List<string>();

        /// <summary>Only files under this folder of each library.</summary>
        [CrawlSetting("Folder", "Only crawl files under this folder of each library (for example Policies/Current).")]
        public string? FolderPath { get; set; } = null;

        /// <summary>Sign-in service base URL.</summary>
        [CrawlSetting("Sign-in URL", "Microsoft Entra base URL. Change it for a national cloud: https://login.microsoftonline.us (GCC High) or https://login.partner.microsoftonline.cn (21Vianet).", Required = true)]
        public string AuthorityUrl { get; set; } = "https://login.microsoftonline.com";

        /// <summary>Microsoft Graph base URL, with its version.</summary>
        [CrawlSetting("Graph URL", "Microsoft Graph base URL with its version. Change it for a national cloud: https://graph.microsoft.us/v1.0 (GCC High) or https://microsoftgraph.chinacloudapi.cn/v1.0 (21Vianet).", Required = true)]
        public string GraphUrl { get; set; } = "https://graph.microsoft.com/v1.0";

        #endregion
    }
}
