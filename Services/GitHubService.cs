using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AICodeReviewerAgent.Models;
using Microsoft.Extensions.Logging;
using Octokit;
using Microsoft.IdentityModel.Tokens;

namespace AICodeReviewerAgent.Services;

// GitHubService encapsulates GitHub App authentication and repository operations.
// It provides methods for reading PR files, posting comments, and committing fixes.
public class GitHubService : IGitHubService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<GitHubService> _logger;
    private readonly long _appId;
    private readonly long _installationId;

    public GitHubService(IHttpClientFactory httpClientFactory, ILogger<GitHubService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        _appId = GetEnvironmentLong("GITHUB_APP_ID");
        _installationId = GetEnvironmentLong("GITHUB_INSTALLATION_ID");
    }

    private static long GetEnvironmentLong(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value) || !long.TryParse(value, out var result))
        {
            throw new InvalidOperationException($"Environment variable '{name}' is required and must be a number.");
        }
        return result;
    }
    private string GenerateJwtToken()
    {
        // Generate a short-lived JWT for GitHub App authentication.
        var privateKey = Environment.GetEnvironmentVariable("GITHUB_PRIVATE_KEY");
        if (string.IsNullOrWhiteSpace(privateKey))
            throw new InvalidOperationException("Environment variable 'GITHUB_PRIVATE_KEY' is required.");

        // Do NOT use 'using' here — RSA must stay alive until WriteToken() completes
        var rsa = RSA.Create();
        rsa.ImportFromPem(privateKey.ToCharArray());

    // Pass 'true' so RsaSecurityKey takes ownership and disposes RSA when it's done
    var securityKey = new RsaSecurityKey(rsa) { KeyId = _appId.ToString() };
    var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.RsaSha256);

    var now = DateTimeOffset.UtcNow;
    var claims = new[]
    {
        new Claim(JwtRegisteredClaimNames.Iat, now.AddSeconds(-30).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
        new Claim(JwtRegisteredClaimNames.Iss, _appId.ToString()),
    };

    var jwtToken = new JwtSecurityToken(
        claims: claims,
        expires: DateTime.UtcNow.AddMinutes(9),
        signingCredentials: credentials
    );

    // RSA is still alive here because RsaSecurityKey owns it now
    return new JwtSecurityTokenHandler().WriteToken(jwtToken);
}

    private GitHubClient CreateAppClient()
    {
        var jwt = GenerateJwtToken();
        var productHeader = new ProductHeaderValue("ai-code-reviewer-agent");
        var client = new GitHubClient(productHeader)
        {
            Credentials = new Credentials(jwt, AuthenticationType.Bearer)
        };
        return client;
    }

    private async Task<GitHubClient> CreateInstallationClientAsync()
    {
        var appClient = CreateAppClient();
        var token = await appClient.GitHubApps.CreateInstallationToken(_installationId);

        var installClient = new GitHubClient(new ProductHeaderValue("ai-code-reviewer-agent"))
        {
            Credentials = new Credentials(token.Token)
        };

        return installClient;
    }

    public async Task<string> GetInstallationTokenAsync()
    {
        var appClient = CreateAppClient();
        var token = await appClient.GitHubApps.CreateInstallationToken(_installationId);
        return token.Token;
    }

    public async Task<IReadOnlyList<PRFile>> GetPullRequestFilesAsync(string owner, string repo, int pullNumber)
    {
        var installClient = await CreateInstallationClientAsync();
        var files = await installClient.PullRequest.Files(owner, repo, pullNumber);

        return files.Select(f => new PRFile
        {
            FileName = f.FileName,
            Patch = f.Patch ?? string.Empty,
            Status = f.Status ?? string.Empty,
            Additions = f.Additions,
            Deletions = f.Deletions
        }).ToList();
    }

    public async Task<string> GetPullRequestHeadShaAsync(string owner, string repo, int pullNumber)
    {
        var installClient = await CreateInstallationClientAsync();
        var pr = await installClient.PullRequest.Get(owner, repo, pullNumber);
        return pr.Head.Sha;
    }

    public async Task<string> GetFileContentAsync(string owner, string repo, string path, string refSha)
    {
        var installClient = await CreateInstallationClientAsync();
        var contents = await installClient.Repository.Content.GetAllContents(owner, repo, path);
        return contents.FirstOrDefault()?.Content ?? string.Empty;
    }

public async Task PostReviewCommentAsync(string owner, string repo, int pullNumber, ReviewComment comment)
{
    var token = await GetInstallationTokenAsync();
    var client = _httpClientFactory.CreateClient();

    var url = $"https://api.github.com/repos/{owner}/{repo}/issues/{pullNumber}/comments";

    var formatted = $"**{comment.FilePath}** (line {comment.Line}):\n{comment.Message}";

    var payload = System.Text.Json.JsonSerializer.Serialize(new { body = formatted });

    using var request = new HttpRequestMessage(HttpMethod.Post, url)
    {
        Content = new StringContent(payload, Encoding.UTF8, "application/json")
    };

    request.Headers.Add("Authorization", $"Bearer {token}");
    request.Headers.Add("User-Agent", "ai-code-reviewer-agent");
    request.Headers.Add("Accept", "application/vnd.github+json");
    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

    using var response = await client.SendAsync(request);

    if (!response.IsSuccessStatusCode)
    {
        var error = await response.Content.ReadAsStringAsync();
        _logger.LogError("Failed to post comment: {StatusCode} — {Error}", response.StatusCode, error);
        response.EnsureSuccessStatusCode();
    }
}

public async Task PostIssueCommentAsync(string owner, string repo, int issueNumber, string body)
{
    var token = await GetInstallationTokenAsync();
    var client = _httpClientFactory.CreateClient();

    var url = $"https://api.github.com/repos/{owner}/{repo}/issues/{issueNumber}/comments";

    var payload = System.Text.Json.JsonSerializer.Serialize(new { body });

    using var request = new HttpRequestMessage(HttpMethod.Post, url)
    {
        Content = new StringContent(payload, Encoding.UTF8, "application/json")
    };

    request.Headers.Add("Authorization", $"Bearer {token}");
    request.Headers.Add("User-Agent", "ai-code-reviewer-agent");
    request.Headers.Add("Accept", "application/vnd.github+json");
    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

    using var response = await client.SendAsync(request);

    if (!response.IsSuccessStatusCode)
    {
        var error = await response.Content.ReadAsStringAsync();
        _logger.LogError("Failed to post issue comment: {StatusCode} — {Error}", response.StatusCode, error);
        response.EnsureSuccessStatusCode();
    }
}
public async Task<string> GetPullRequestBranchAsync(string owner, string repo, int pullNumber)
{
    var installClient = await CreateInstallationClientAsync();
    var pr = await installClient.PullRequest.Get(owner, repo, pullNumber);
    return pr.Head.Ref;
}

public async Task<(string content, string sha)> GetFileContentAndShaAsync(
    string owner, string repo, string path, string refSha)
{
    var token  = await GetInstallationTokenAsync();
    var client = _httpClientFactory.CreateClient();

    var url = $"https://api.github.com/repos/{owner}/{repo}/contents/{path}?ref={refSha}";

    using var request = new HttpRequestMessage(HttpMethod.Get, url);
    request.Headers.Add("Authorization", $"Bearer {token}");
    request.Headers.Add("User-Agent", "ai-code-reviewer-agent");
    request.Headers.Add("Accept", "application/vnd.github+json");
    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

    using var response = await client.SendAsync(request);

    if (!response.IsSuccessStatusCode)
    {
        var error = await response.Content.ReadAsStringAsync();
        _logger.LogError("Failed to get file content: {StatusCode} — {Error}", response.StatusCode, error);
        response.EnsureSuccessStatusCode();
    }

    var json      = await response.Content.ReadAsStringAsync();
    using var doc = System.Text.Json.JsonDocument.Parse(json);
    var root      = doc.RootElement;

    var encodedContent = root.GetProperty("content").GetString() ?? string.Empty;
    var fileSha        = root.GetProperty("sha").GetString() ?? string.Empty;

    var decoded = Encoding.UTF8.GetString(
        Convert.FromBase64String(encodedContent.Replace("\n", "")));

    return (decoded, fileSha);
}

public async Task CommitFileAsync(
    string owner, string repo, string branch,
    string filePath, string newContent,
    string fileSha, string commitMessage)
{
    var token  = await GetInstallationTokenAsync();
    var client = _httpClientFactory.CreateClient();

    var url            = $"https://api.github.com/repos/{owner}/{repo}/contents/{filePath}";
    var encodedContent = Convert.ToBase64String(Encoding.UTF8.GetBytes(newContent));

    var payload = System.Text.Json.JsonSerializer.Serialize(new
    {
        message = commitMessage,
        content = encodedContent,
        sha     = fileSha,
        branch  = branch
    });

    using var request = new HttpRequestMessage(HttpMethod.Put, url)
    {
        Content = new StringContent(payload, Encoding.UTF8, "application/json")
    };
    request.Headers.Add("Authorization", $"Bearer {token}");
    request.Headers.Add("User-Agent", "ai-code-reviewer-agent");
    request.Headers.Add("Accept", "application/vnd.github+json");
    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

    using var response = await client.SendAsync(request);

    if (!response.IsSuccessStatusCode)
    {
        var error = await response.Content.ReadAsStringAsync();
        _logger.LogError("Failed to commit file: {StatusCode} — {Error}", response.StatusCode, error);
        response.EnsureSuccessStatusCode();
    }

    _logger.LogInformation("Committed fix to {FilePath} on branch {Branch}", filePath, branch);
}
}
