using System;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>
    /// A saved report failed to run (<see cref="DbManager.GetSavedQueryData"/> answered with a
    /// failed <see cref="QueryResponse"/>): thrown by <see cref="ScheduledEmailManager"/> instead
    /// of emailing an empty spreadsheet. <see cref="Response"/> carries the failure.
    /// </summary>
    public class ReportRunException : Exception
    {
        public ReportRunException(QueryResponse response)
            : base(response.ErrorText ?? "The query could not be executed.")
        {
            Response = response;
        }

        public QueryResponse Response { get; }
    }

    /// <summary>
    /// The report's saved definition can't be run at all (<see cref="QueryResponse.DefinitionRejected"/>):
    /// running it again won't help, so the scheduled job isn't retried.
    /// </summary>
    public sealed class ReportDefinitionException : ReportRunException
    {
        public ReportDefinitionException(QueryResponse response) : base(response) { }
    }
}
