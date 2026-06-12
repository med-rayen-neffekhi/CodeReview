# AI Code Reviewer Agent (GitHub App) - .NET 8

## Overview

AI Code Reviewer Agent is a .NET 8 GitHub App that automatically reviews pull requests and answers developer questions using Google Gemini. It is built with ASP.NET Core and designed to run as a webhook receiver for GitHub events.

### What it does

- Reviews pull request diffs and posts structured comments
- Supports developer questions using `@agentreview` mentions
- Authenticates as a GitHub App using JWT and installation tokens
- Validates webhook signatures with HMAC-SHA256

---

## Architecture

### Main components

- `Controllers/WebhookController.cs` — Receives GitHub webhooks and routes events
- `Services/ReviewService.cs` — Coordinates PR review analysis
- `Services/InteractionService.cs` — Handles `@agentreview` comment questions
- `Services/GitHubService.cs` — Interacts with GitHub via Octokit
- `Services/GeminiService.cs` — Calls Google Gemini to generate review findings
- `Services/CommentService.cs` — Posts review comments and replies

### Flow

#### Pull request review

1. GitHub sends a `pull_request` webhook event.
2. `WebhookController` validates the signature.
3. `ReviewService` fetches changed files from GitHub.
4. `GeminiService` generates a review from the diff.
5. Parsed comments are posted back to the PR.

#### Developer Q&A

1. A comment contains `@agentreview`.
2. `WebhookController` sends it to `InteractionService`.
3. The service builds PR context and asks Gemini.
4. An answer is posted as a reply.

---

## Key Features

- Automatic PR diff analysis
- Structured review comments with severity markers
- Developer question handling via comment mention
- GitHub App authentication and installation token generation
- Webhook security with optional secret validation
- Retry logic for external Gemini API calls

---

## Environment Variables

| Variable | Required | Description |
|----------|----------|-------------|
| `GITHUB_APP_ID` | Yes* | GitHub App ID |
| `GITHUB_INSTALLATION_ID` | Yes* | Installation ID for the app on the repo |
| `GITHUB_PRIVATE_KEY` | Yes* | GitHub App private key (PEM) |
| `GITHUB_WEBHOOK_SECRET` | No | Webhook HMAC secret for signature validation |
| `GEMINI_API_KEY` | Yes | API key for Google Gemini |

---

## Setup

### Prerequisites

- .NET 8 SDK
- Docker (if using container deployment)
- GitHub App configured with webhook events
- Google Gemini API credentials

### Local development

1. Set environment variables.
2. Run the application with `dotnet run`.
3. Expose the app to GitHub with a tunnel such as ngrok, if needed.

Example PowerShell setup:

```powershell
$env:GITHUB_APP_ID = "123456"
$env:GITHUB_INSTALLATION_ID = "789012"
$env:GITHUB_PRIVATE_KEY = @"
-----BEGIN RSA PRIVATE KEY-----
...
-----END RSA PRIVATE KEY-----
"@
$env:GEMINI_API_KEY = "AIzaSy..."
$env:GITHUB_WEBHOOK_SECRET = "your_webhook_secret"

dotnet run
```

---

## Endpoints

- `GET /` — Health check
- `POST /api/webhook` — GitHub webhook receiver

---

## Sample Payloads

The repository includes sample webhook payloads:

- `test_payload.json` — example `pull_request` event
- `test_comment_payload.json` — example `issue_comment` event with `@agentreview`

---

## Dependencies

The project uses:

- `Octokit` for GitHub API calls
- `Microsoft.AspNetCore.Mvc.NewtonsoftJson` for JSON handling
- `System.IdentityModel.Tokens.Jwt` for JWT authentication
- `LangChain.Net` for future AI orchestration support
- `Swashbuckle.AspNetCore` for Swagger documentation

---

## Notes

- `GeminiService` sends deterministic reviews with temperature set to `0.0`.
- `ReviewService` falls back to a summary comment when Gemini response parsing fails.

---

## Future Enhancements

- Historical analysis and learning from past review results
- Expanded review scope for related files beyond the diff
- Dashboard for top issues and review trends
- Authenticated Swagger/UI access
