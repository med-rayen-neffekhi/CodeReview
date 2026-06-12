using AICodeReviewerAgent.Models;

namespace AICodeReviewerAgent.Services;

// Interface for AI prompt generation and answer retrieval.
public interface IGeminiService
{
    // Analyzes changed files in a PR and generates structured review findings
    Task<string> GenerateReviewAsync(IReadOnlyList<PRFile> changedFiles, string owner, string repo, int pullRequestNumber);
    
    // Creates a natural language summary of all review findings
    Task<string> GenerateReviewSummaryAsync(IReadOnlyList<ReviewComment> comments, IReadOnlyList<PRFile> files, int score);
    
    // Answers developer questions based on code changes in the current PR
    Task<string> AnswerQuestionAsync(string owner, string repo, int pullRequestNumber, string developerQuestion, string codeContext);
}
