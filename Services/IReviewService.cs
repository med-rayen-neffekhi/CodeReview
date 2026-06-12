using AICodeReviewerAgent.Models;

namespace AICodeReviewerAgent.Services;

// Interface for pull request review orchestration.
public interface IReviewService
{
    // Orchestrates the complete code review process for a pull request
    Task<IReadOnlyList<ReviewComment>> AnalyzePullRequestAsync(string owner, string repo, int pullRequestNumber);
}
