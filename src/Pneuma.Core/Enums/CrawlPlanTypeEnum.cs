namespace Pneuma.Core.Enums
{
    using System.Text.Json.Serialization;

    /// <summary>What a crawl plan crawls.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum CrawlPlanTypeEnum
    {
        /// <summary>A web site: start URLs, followed links, and the site map, within a scope.</summary>
        Web,
        /// <summary>The URLs listed in sitemaps and sitemap indexes, with their last-modified dates.</summary>
        Sitemap,
        /// <summary>Objects in an Amazon S3 or S3-compatible bucket.</summary>
        S3,
        /// <summary>Files on a CIFS/SMB share.</summary>
        Cifs,
        /// <summary>Files on an NFS export.</summary>
        Nfs,
        /// <summary>Files in a GitHub repository (default branch).</summary>
        GitHub,
        /// <summary>Blobs in an Azure Blob Storage container.</summary>
        AzureBlob,
        /// <summary>Objects in a Google Cloud Storage bucket.</summary>
        GoogleCloud,
        /// <summary>Files in a folder on the Pneuma server, under an administrator-allowed root.</summary>
        LocalFolder,

        /// <summary>The document libraries of SharePoint Online sites, read through Microsoft Graph.</summary>
        SharePoint,

        /// <summary>The rows of a query against a PostgreSQL, MySQL, SQL Server, or SQLite database.</summary>
        Sql,

        /// <summary>The pages of Confluence Cloud spaces.</summary>
        Confluence,

        /// <summary>The issues of Jira Cloud projects.</summary>
        Jira,

        /// <summary>The records of ServiceNow tables, knowledge articles by default.</summary>
        ServiceNow
    }
}
