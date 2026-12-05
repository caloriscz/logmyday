using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Api.Authentication;
using LogMyDay.Api.Security;
using LogMyDay.Shared.DTOs;
using LogMyDay.Shared.Preferences;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;

namespace LogMyDay.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly IAuthService _authService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IAntiforgery _antiforgery;
    private readonly AuthAttemptTracker _attemptTracker;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IUserService userService,
        IAuthService authService,
        IPasswordHasher passwordHasher,
        IAntiforgery antiforgery,
        AuthAttemptTracker attemptTracker,
        ILogger<AuthController> logger)
    {
        _userService = userService;
        _authService = authService;
        _passwordHasher = passwordHasher;
        _antiforgery = antiforgery;
        _attemptTracker = attemptTracker;
        _logger = logger;
    }

    // Same identifier shape as BasicAuthHandler so lockout state is shared across both auth schemes.
    private string BuildAttemptIdentifier(string email)
    {
        var clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return $"{clientIp}:{email}";
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginDto request, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Login attempt for email: {Email}", request.Email);

        if (!ModelState.IsValid)
        {
            _logger.LogWarning("Login attempt with invalid model state for email: {Email}", request.Email);

            return BadRequest(ModelState);
        }

        var identifier = BuildAttemptIdentifier(request.Email);
        if (_attemptTracker.IsBlocked(identifier))
        {
            _logger.LogWarning("Login blocked for email {Email} due to too many failed attempts", request.Email);

            return StatusCode(429, "Too many failed attempts. Please try again later.");
        }

        var user = await _userService.FindByEmail(request.Email, cancellationToken);
        if (user == null || !_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            _logger.LogWarning("Login attempt with invalid credentials for email: {Email}", request.Email);
            _attemptTracker.RecordFailedAttempt(identifier);

            return StatusCode(401, "Invalid email or password.");
        }

        _attemptTracker.RecordSuccessfulAttempt(identifier);
        await _authService.SignInAsync(HttpContext, user);
        _logger.LogInformation("User {UserId} ({Email}) signed in successfully with cookie authentication", user.Id, user.Email);

        // Log cookie information for debugging
        var cookieValue = HttpContext.Response.Headers["Set-Cookie"].FirstOrDefault();
        _logger.LogDebug("Set-Cookie header: {CookieHeader}", cookieValue);

        return NoContent();
    }

    [HttpPost("login-form")]
    [EnableRateLimiting("auth")]
    // Antiforgery is intentionally bypassed: this is the pre-authentication login form, so the
    // caller has no antiforgery token or session yet. The action only authenticates (sets the auth
    // cookie) and does nothing else state-changing; brute force is covered by the rate limiter and
    // progressive lockout.
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> LoginForm(
        [FromForm] string email,
        [FromForm] string password,
        [FromForm] bool remember = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                _logger.LogWarning("Form login attempt with missing credentials for email: {Email}", email);

                return Redirect("/login?error=invalid");
            }

            var identifier = BuildAttemptIdentifier(email);
            if (_attemptTracker.IsBlocked(identifier))
            {
                _logger.LogWarning("Form login blocked for email {Email} due to too many failed attempts", email);

                return Redirect("/login?error=blocked");
            }

            _logger.LogInformation("Looking up user with email: {Email}", email);
            var user = await _userService.FindByEmail(email, cancellationToken);
            if (user == null)
            {
                _logger.LogWarning("Form login attempt with non-existent email: {Email}", email);
                _attemptTracker.RecordFailedAttempt(identifier);

                return Redirect("/login?error=invalid");
            }

            _logger.LogInformation("User found: {UserId}, verifying password", user.Id);
            if (!_passwordHasher.Verify(password, user.PasswordHash))
            {
                _logger.LogWarning("Form login attempt with invalid password for email: {Email}", email);
                _attemptTracker.RecordFailedAttempt(identifier);

                return Redirect("/login?error=invalid");
            }

            _attemptTracker.RecordSuccessfulAttempt(identifier);
            await _authService.SignInAsync(HttpContext, user, remember);
            
            // Log cookie information
            var setCookieHeader = HttpContext.Response.Headers["Set-Cookie"].FirstOrDefault();

            return Redirect("/");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during form login for email: {Email}", email);

            return Redirect("/login?error=failed");
        }
    }

    [HttpPost("logout")]
    [Authorize(AuthenticationSchemes = "lmd-cookie,basic")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var userId = _authService.GetUserId(User);
        await EndWebSignInsOfTheCookie(cancellationToken);
        await _authService.SignOut(HttpContext);
        _logger.LogInformation("User {UserId} logged out", userId);

        return NoContent();
    }

    /// <summary>
    /// Signs the web app's user out. The browser posts this form itself, because only its own
    /// request deletes the cookie it keeps: a call from the page's circuit deletes nothing there.
    /// </summary>
    [HttpPost("logout-form")]
    // As for login-form. SameSite=Lax keeps the cookie from a form on another site, and without the
    // cookie nothing is signed out.
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> LogoutForm(CancellationToken cancellationToken)
    {
        // Also a cookie that is refused, for example one of an old password: it would stay in the
        // browser and be checked on every request until it expires.
        if (Request.Cookies.ContainsKey(CookieSession.CookieName))
        {
            var userId = _authService.GetUserId(User);
            await EndWebSignInsOfTheCookie(cancellationToken);
            await _authService.SignOut(HttpContext);
            _logger.LogInformation("User {UserId} logged out", userId);
        }

        return Redirect("/login");
    }

    /// <summary>
    /// A logout with the sign-in cookie ends every web sign-in of the account: other browsers, tabs
    /// still open and copied cookies are refused from their next request. A logout with Basic auth
    /// (the CLI) leaves them alone, and a refused cookie has no account to sign out.
    /// </summary>
    private async Task EndWebSignInsOfTheCookie(CancellationToken cancellationToken)
    {
        var signedInWithTheCookie = User.Identities.Any(identity =>
            identity.IsAuthenticated && identity.AuthenticationType == CookieSession.AuthenticationScheme);

        if (signedInWithTheCookie && _authService.GetUserId(User) is { } userId)
        {
            await _userService.EndWebSignIns(userId, cancellationToken);
        }
    }

    [HttpGet("me")]
    [Authorize(AuthenticationSchemes = "lmd-cookie,basic")]
    public async Task<IActionResult> GetCurrentUser(CancellationToken cancellationToken)
    {
        var userId = _authService.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var user = await _userService.Get(userId.Value, cancellationToken);
        if (user == null)
        {
            return NotFound();
        }

        var userDto = new CurrentUserDto(
            user.Id,
            user.Email,
            user.DisplayName,
            user.IsAdmin,
            user.Culture,
            user.TimeZone,
            ActivityFilterPreferences.NormalizeDisplayType(user.ActivityDisplayType),
            ActivityFilterPreferences.NormalizeActivitySortOrder(user.ActivitySortOrder),
            ActivityFilterPreferences.NormalizePeriodSort(user.ActivityPeriodSort));

        return Ok(userDto);
    }

    [HttpGet("csrf")]
    [Authorize(AuthenticationSchemes = "lmd-cookie,basic")]
    public IActionResult GetCsrfToken()
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        var token = new CsrfTokenDto(tokens.RequestToken!);

        return Ok(token);
    }

}
