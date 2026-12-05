using LogMyDay.Api.Application.Helpers;
using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Shared.DTOs;
using LogMyDay.Shared.Preferences;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace LogMyDay.Api.Controllers;

[ApiController]
[Route("api/users")]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly IAuthService _authService;
    private readonly IApiKeyService _apiKeys;
    private readonly ILogger<UsersController> _logger;

    public UsersController(
        IUserService userService,
        IAuthService authService,
        IApiKeyService apiKeys,
        ILogger<UsersController> logger)
    {
        _userService = userService;
        _authService = authService;
        _apiKeys = apiKeys;
        _logger = logger;
    }

    [HttpGet]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> GetUsers(CancellationToken cancellationToken)
    {
        var users = await _userService.List(cancellationToken);
        var userDtos = users
            .Select(u => new UserDto(
                u.Id,
                u.Email,
                u.DisplayName,
                u.IsAdmin,
                u.CreatedUtc,
                u.UpdatedUtc,
                u.Culture,
                u.TimeZone,
                ActivityFilterPreferences.NormalizeDisplayType(u.ActivityDisplayType),
                ActivityFilterPreferences.NormalizeActivitySortOrder(u.ActivitySortOrder),
                ActivityFilterPreferences.NormalizePeriodSort(u.ActivityPeriodSort)))
            .ToList();

        return Ok(userDtos);
    }

    [HttpPost]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserDto request, CancellationToken cancellationToken)
    {
        try
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            if (string.IsNullOrWhiteSpace(request.Email) || !EmailValidator.IsValidEmail(request.Email))
            {
                return BadRequest("Valid email is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 10)
            {
                return BadRequest("Password must be at least 10 characters long.");
            }

            if (string.IsNullOrWhiteSpace(request.Culture))
            {
                return BadRequest("Culture is required.");
            }

            if (string.IsNullOrWhiteSpace(request.TimeZone))
            {
                return BadRequest("Time zone is required.");
            }

            var actorId = _authService.GetUserId(User);
            
            if (actorId == null)
            {
                return Unauthorized();
            }

            var user = await _userService.CreateUser(
                request.Email,
                request.Password,
                request.DisplayName,
                request.IsAdmin,
                request.Culture.Trim(),
                request.TimeZone.Trim(),
                actorId.Value,
                cancellationToken);

            var userDto = new UserDto(
                user.Id,
                user.Email,
                user.DisplayName,
                user.IsAdmin,
                user.CreatedUtc,
                user.UpdatedUtc,
                user.Culture,
                user.TimeZone,
                ActivityFilterPreferences.NormalizeDisplayType(user.ActivityDisplayType),
                ActivityFilterPreferences.NormalizeActivitySortOrder(user.ActivitySortOrder),
                ActivityFilterPreferences.NormalizePeriodSort(user.ActivityPeriodSort));
            return CreatedAtAction(nameof(GetUsers), new { id = user.Id }, userDto);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPatch("{id}")]
    [Authorize] // Requires authentication, but users can update their own profile
    public async Task<IActionResult> UpdateUser(Guid id, [FromBody] UpdateUserDto request, CancellationToken cancellationToken)
    {
        try
        {
            if (!ModelState.IsValid)
            {
                _logger.LogWarning("Update user request has invalid model state");
                return BadRequest(ModelState);
            }

            if (!string.IsNullOrWhiteSpace(request.Email) && !EmailValidator.IsValidEmail(request.Email))
            {
                return BadRequest("Valid email is required.");
            }

            if (request.Culture != null && string.IsNullOrWhiteSpace(request.Culture))
            {
                return BadRequest("Culture is required.");
            }

            if (request.TimeZone != null && string.IsNullOrWhiteSpace(request.TimeZone))
            {
                return BadRequest("Time zone is required.");
            }

            var actorId = _authService.GetUserId(User);
            if (actorId == null)
            {
                return Unauthorized();
            }

            var user = await _userService.Update(
                id,
                request.Email,
                request.DisplayName,
                request.IsAdmin,
                request.Culture?.Trim(),
                request.TimeZone?.Trim(),
                actorId.Value,
                cancellationToken,
                request.ActivityDisplayType?.Trim(),
                request.ActivitySortOrder?.Trim(),
                request.ActivityPeriodSort?.Trim());

            var userDto = new UserDto(
                user.Id,
                user.Email,
                user.DisplayName,
                user.IsAdmin,
                user.CreatedUtc,
                user.UpdatedUtc,
                user.Culture,
                user.TimeZone,
                ActivityFilterPreferences.NormalizeDisplayType(user.ActivityDisplayType),
                ActivityFilterPreferences.NormalizeActivitySortOrder(user.ActivitySortOrder),
                ActivityFilterPreferences.NormalizePeriodSort(user.ActivityPeriodSort));
            return Ok(userDto);
        }
        catch (ArgumentException)
        {
            return NotFound();
        }
        catch (UnauthorizedAccessException ex)
        {
            return Forbid(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> DeleteUser(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var actorId = _authService.GetUserId(User);
            if (actorId == null)
            {
                return Unauthorized();
            }

            await _userService.Delete(id, actorId.Value, cancellationToken);
            return NoContent();
        }
        catch (ArgumentException)
        {
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Every user's API keys, or one user's, for an admin: owner, name, prefix, scope and dates,
    /// never the token or its hash. Active keys only unless <paramref name="includeInactive"/>.
    /// </summary>
    [HttpGet("api-keys")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<ActionResult<IList<AdminApiKeyDto>>> GetApiKeys([FromQuery] Guid? userId, [FromQuery] bool includeInactive, CancellationToken cancellationToken)
    {
        return Ok(await _apiKeys.ListAll(userId, includeInactive, cancellationToken));
    }

    /// <summary>Revokes a user's API key; anything using it is refused from then on. Revoking twice changes nothing.</summary>
    [HttpDelete("{userId:guid}/api-keys/{keyId:int}")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> RevokeApiKey(Guid userId, int keyId, CancellationToken cancellationToken)
    {
        var actorId = _authService.GetUserId(User);
        if (actorId == null)
        {
            return Unauthorized();
        }

        try
        {
            await _apiKeys.Revoke(userId, keyId, cancellationToken);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }

        _logger.LogInformation("Admin {ActorId} revoked API key {KeyId} of user {UserId}", actorId.Value, keyId, userId);

        return NoContent();
    }
}
