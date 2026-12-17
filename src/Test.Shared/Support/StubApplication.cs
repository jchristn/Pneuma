namespace Test.Shared.Support
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;

    /// <summary>Records, people, and sign-in shared by the application stubs.</summary>
    public abstract class StubApplication : IDisposable
    {
        #region Public-Members

        /// <summary>The loopback service.</summary>
        public StubApi Api { get; } = new StubApi();

        /// <summary>Records in the order they were added.</summary>
        public List<StubRecord> Records { get; } = new List<StubRecord>();

        /// <summary>Account id to display name; a null name is hidden.</summary>
        public Dictionary<string, string?> People { get; } = new Dictionary<string, string?>(StringComparer.Ordinal) { { "acc-ada", "Ada Byron" }, { "acc-grace", "Grace Hopper" }, { "acc-hidden", null } };

        /// <summary>Records per page, at most.</summary>
        public int PageSize { get; set; } = 100;

        /// <summary>Containers that the account cannot read.</summary>
        public HashSet<string> Unreadable { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Called after each listing page is served, with its number from 1.</summary>
        public Action<int>? AfterPage { get; set; } = null;

        #endregion

        #region Private-Members

        /// <summary>User name that is accepted.</summary>
        protected const string User = "reader@example.com";

        /// <summary>Password or API token that is accepted.</summary>
        protected const string Secret = "tok-123";

        private bool _Disposed = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>Start the stub.</summary>
        protected StubApplication()
        {
            Api.Handler = request => IsSignedIn(request) ? Answer(request) : StubApi.Json(new { message = "Client must be authenticated to access this resource." }, 401);
        }

        #endregion

        #region Public-Methods

        /// <summary>Add a record.</summary>
        /// <param name="container">Space, project, or table.</param>
        /// <param name="id">Id.</param>
        /// <param name="title">Title.</param>
        /// <param name="parentId">Id of what contains it, or null.</param>
        /// <param name="authorId">Author's account id.</param>
        /// <returns>The record.</returns>
        public StubRecord Add(string container, string id, string title, string? parentId = null, string? authorId = "acc-ada")
        {
            StubRecord record = new StubRecord { Container = container, Id = id, Key = id, Title = title, Body = "<p>" + title + " text.</p>", ParentId = parentId, AuthorId = authorId };
            Records.Add(record);
            return record;
        }

        /// <summary>Change a record and give it a new version and time.</summary>
        /// <param name="id">Id.</param>
        /// <param name="change">The change.</param>
        public void Change(string id, Action<StubRecord> change)
        {
            StubRecord record = Records.Single(r => r.Id == id);
            record.Version++;
            record.UpdatedUtc = DateTime.UtcNow;
            change(record);
        }

        /// <summary>Delete a record.</summary>
        /// <param name="id">Id.</param>
        public void Delete(string id)
        {
            Records.RemoveAll(r => r.Id == id);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        #endregion

        #region Private-Methods

        /// <summary>Answer a signed-in request.</summary>
        /// <param name="request">The request.</param>
        /// <returns>The answer, or null for 404.</returns>
        protected abstract StubPage? Answer(StubApiRequest request);

        /// <summary>True when a request carries the right credentials.</summary>
        /// <param name="request">The request.</param>
        /// <returns>True when signed in.</returns>
        protected virtual bool IsSignedIn(StubApiRequest request)
        {
            return request.Authorization == "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(User + ":" + Secret));
        }

        /// <summary>Dispose resources.</summary>
        /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_Disposed) return;
            if (disposing) Api.Dispose();
            _Disposed = true;
        }

        #endregion
    }
}
