using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AICodeReviewerAgent.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace AICodeReviewerAgent.Controllers;

// WebhookController receives GitHub events and delegates processing to service classes.
// It validates incoming requests and keeps the webhook response fast by processing events asynchronously.
[ApiController]
public class WebhookController : ControllerBase
{
    // Dependency: orchestrates PR reviews
    private readonly IReviewService _reviewService;
    
    // Dependency: posts comments on PR findings
    private readonly ICommentService _commentService;
    
    // Dependency: handles developer mentions and interactions
    private readonly IInteractionService _interactionService;
    
    // Dependency: logger for recording operations
    private readonly ILogger<WebhookController> _logger;

    // Constructor: inject all dependencies
    public WebhookController(IReviewService reviewService, ICommentService commentService, IInteractionService interactionService, ILogger<WebhookController> logger)
    {
        _reviewService = reviewService;
        _commentService = commentService;
        _interactionService = interactionService;
        _logger = logger;
    }

    // Health check endpoint — returns OK to confirm service is running
    [HttpGet("/")]
    public IActionResult HealthCheck()
    {
        return Ok("AI Code Reviewer Agent is running");
    }

    // Main webhook endpoint that receives GitHub events
   [HttpPost("api/webhook")]
public async Task<IActionResult> Post()
{
    // Extract GitHub webhook signature from headers for validation
    var signature = Request.Headers["X-Hub-Signature-256"].ToString();
    
    // Extract event type to determine what GitHub action triggered this webhook
    var eventType = Request.Headers["X-GitHub-Event"].ToString();

    // Read the request body (JSON payload)
    using var sr  = new StreamReader(Request.Body);
    var payload   = await sr.ReadToEndAsync();

    // Validate that request came from GitHub using the shared webhook secret
    if (!ValidateSignature(payload, signature))
    {
        _logger.LogWarning("Invalid GitHub webhook signature.");
        return Unauthorized("Invalid signature");
    }

    // Check that GitHub sent an event type header
    if (string.IsNullOrEmpty(eventType))
    {
        _logger.LogWarning("Missing GitHub event header");
        return BadRequest("Missing X-GitHub-Event header");
    }

    // Return 200 immediately — GitHub marks delivery failed if we take > 10s
    // Process the event asynchronously without blocking the response
    _ = Task.Run(async () =>
    {
        try
        {
            // Parse the JSON payload
            var document = JsonDocument.Parse(payload);
            var root     = document.RootElement;

            // Route the event to the appropriate handler
            switch (eventType)
            {
                // Handle PR opened, updated, or closed
                case "pull_request":
                    await HandlePullRequestEvent(root);
                    break;
                
                // Handle comments on issues or PRs
                case "issue_comment":
                    await HandleIssueCommentEvent(root);
                    break;
                
                // Log unknown event types but don't error
                default:
                    _logger.LogInformation("Unhandled event type: {EventType}", eventType);
                    break;
            }
        }
        catch (Exception ex)
        {
            // Log any unhandled errors
            _logger.LogError(ex, "Unhandled error processing GitHub event {Event}", eventType);
        }
    });

    // Return OK immediately so GitHub doesn't retry
    return Ok();
}

    // Validates that a webhook request actually came from GitHub using HMAC-SHA256
    private static bool ValidateSignature(string payload, string signatureHeader)
    {
        // Retrieve the webhook secret from environment variables
        var secret = Environment.GetEnvironmentVariable("GITHUB_WEBHOOK_SECRET");
        
        // Skip validation if no secret configured (useful for local/dev)
        if (string.IsNullOrEmpty(secret))
        {
            return true;
        }

        // GitHub signature must start with "sha256=" prefix
        if (string.IsNullOrEmpty(signatureHeader) || !signatureHeader.StartsWith("sha256="))
            return false;

        // Extract just the hash part
        var signature = signatureHeader.Substring("sha256=".Length);

        // Create HMAC-SHA256 hasher using the webhook secret as key
        using var hasher = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        
        // Compute the hash of the payload
        var hash = hasher.ComputeHash(Encoding.UTF8.GetBytes(payload));
        
        // Convert to lowercase hex string
        var computed = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();

        return computed.Equals(signature, StringComparison.OrdinalIgnoreCase);
    }

    private async Task HandlePullRequestEvent(JsonElement payload)
    {
        if (!payload.TryGetProperty("action", out var actionElement))
            return;

        var action = actionElement.GetString();
        if (action is not ("opened" or "synchronize" or "reopened"))
            return;

        if (!payload.TryGetProperty("pull_request", out var prElement) ||
            !payload.TryGetProperty("repository", out var repoElement))
            return;

        var prNumber = prElement.GetProperty("number").GetInt32();
        var owner = repoElement.GetProperty("owner").GetProperty("login").GetString() ?? string.Empty;
        var repo = repoElement.GetProperty("name").GetString() ?? string.Empty;

        var comments = await _reviewService.AnalyzePullRequestAsync(owner, repo, prNumber);
        await _commentService.PostCommentsAsync(owner, repo, prNumber, comments);
    }

private async Task HandleIssueCommentEvent(JsonElement payload)
{
    if (!payload.TryGetProperty("action", out var actionElement) || actionElement.GetString() != "created")
        return;

    if (!payload.TryGetProperty("comment", out var commentElement) ||
        !payload.TryGetProperty("issue", out var issueElement)    ||
        !payload.TryGetProperty("repository", out var repoElement))
        return;

    var commentBody = commentElement.GetProperty("body").GetString() ?? string.Empty;
    if (!commentBody.Contains("@agentreview", StringComparison.OrdinalIgnoreCase))
        return;

    var owner       = repoElement.GetProperty("owner").GetProperty("login").GetString() ?? string.Empty;
    var repo        = repoElement.GetProperty("name").GetString() ?? string.Empty;
    var issueNumber = issueElement.GetProperty("number").GetInt32();

    await _interactionService.HandleAgentReviewMentionAsync(
        owner, repo, issueNumber, issueNumber, commentBody);
}

}
