namespace Pneuma.Core.Ingestion.Models
{
    using System;
    using Pneuma.Core.Ingestion.Graph;

    /// <summary>A link's content as retrieved for ingestion.</summary>
    public class ResolvedContent
    {
        #region Public-Members

        /// <summary>The content bytes. Never null.</summary>
        public byte[] Bytes
        {
            get { return _Bytes; }
            set { _Bytes = value ?? Array.Empty<byte>(); }
        }

        /// <summary>
        /// The document type the content was declared as (for example Markdown or Json), which skips type detection;
        /// null when the type must be detected.
        /// </summary>
        public string? DeclaredDocumentType { get; set; } = null;

        /// <summary>
        /// Nodes and relationships the source states outright (a mapped row, a page's parent and author), added to the graph
        /// beside what the model finds; null when there are none.
        /// </summary>
        public CandidateSubgraph? Facts { get; set; } = null;

        /// <summary>
        /// False when <see cref="Facts"/> is the whole graph contribution: no model classifies or summarizes the content, which
        /// may be empty and is otherwise only chunked and embedded. Default true.
        /// </summary>
        public bool UsesModel { get; set; } = true;

        #endregion

        #region Private-Members

        private byte[] _Bytes = Array.Empty<byte>();

        #endregion
    }
}
