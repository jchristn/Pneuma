namespace Pneuma.Sdk.Models
{
    using System.Collections.Generic;

    /// <summary>Settings for a SharePoint Online crawl plan: the document libraries of one or more sites, read through Microsoft Graph.</summary>
    public class SharePointCrawlSettings
    {
        /// <summary>Microsoft Entra tenant id.</summary>
        public string TenantId { get; set; } = string.Empty;

        /// <summary>Application (client) id.</summary>
        public string ClientId { get; set; } = string.Empty;

        /// <summary>How the application signs in: ClientSecret or Certificate.</summary>
        public string Authentication { get; set; } = "ClientSecret";

        /// <summary>Client secret. Write-only.</summary>
        public string? ClientSecret { get; set; } = null;

        /// <summary>Certificate with its private key. Write-only.</summary>
        public string? Certificate { get; set; } = null;

        /// <summary>Password of the certificate's private key. Write-only.</summary>
        public string? CertificatePassword { get; set; } = null;

        /// <summary>Site URLs or site ids.</summary>
        public List<string> Sites { get; set; } = new List<string>();

        /// <summary>Library names or drive ids; empty for every library.</summary>
        public List<string> Drives { get; set; } = new List<string>();

        /// <summary>Only files under this folder of each library.</summary>
        public string? FolderPath { get; set; } = null;

        /// <summary>Sign-in service base URL.</summary>
        public string AuthorityUrl { get; set; } = "https://login.microsoftonline.com";

        /// <summary>Microsoft Graph base URL, with its version.</summary>
        public string GraphUrl { get; set; } = "https://graph.microsoft.com/v1.0";
    }
}
