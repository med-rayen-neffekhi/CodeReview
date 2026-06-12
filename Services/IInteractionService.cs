namespace AICodeReviewerAgent.Services;

// Interface for handling developer interactions through GitHub comments.
public interface IInteractionService
{
    // Processes developer interactions when the agent is mentioned in a comment
    // Supports @agentreview mentions for questions and fix approvals
    Task HandleAgentReviewMentionAsync(string owner, string repo, int issueNumber, int pullRequestNumber, string body);

}
