using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using LogMyDay.Api.Application.Interfaces;
using LogMyDay.Api.Application.Services;
using LogMyDay.Api.Infrastructure.Data;
using LogMyDay.Api.Security;
using LogMyDay.Domain.Entities;
using LogMyDay.Domain.Enums;
using LogMyDay.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogMyDay.Api.IntegrationTests;

/// <summary>
/// The admin's view of every user's API keys over REST: admins list and revoke any key, the token
/// and its hash never leave, and the AdminOnly rules of keys apply (an admin's read-write key yes,
/// a read-only key or a non-admin no).
/// </summary>
public class AdminApiKeysEndpointTests : IClassFixture<CustomWebApplicationFactory>
{
    private const string AdminEmail = "keys-admin@example.com";
    private const string AdminPassword = "Keys-Admin-Passw0rd";

    private readonly CustomWebApplicationFactory _factory;

    public AdminApiKeysEndpointTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Admin_ListsEveryUsersKeys_WithTheOwner_ButNeverTheTokenOrHash()
    {
        var (token, keyId, ownerId) = await CreateKeyAsync(CustomWebApplicationFactory.TestUserEmail);
        var client = await AdminClientAsync();

        var response = await client.GetAsync("/api/users/api-keys");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(token, json);
        Assert.DoesNotContain(ApiKeyService.Hash(token), json);
        var keys = await response.Content.ReadFromJsonAsync<List<AdminApiKeyDto>>();
        var key = Assert.Single(keys!, k => k.Id == keyId);
        Assert.Equal(ownerId, key.UserId);
        Assert.Equal(CustomWebApplicationFactory.TestUserEmail, key.UserEmail);
        Assert.Equal(token[..ApiKeyService.PrefixLength], key.Prefix);
        Assert.Equal("ReadWrite", key.Scope);
        // The seeded keys of the other users are there too.
        Assert.Contains(keys!, k => k.UserEmail == CustomWebApplicationFactory.McpUserEmail);
    }

    [Fact]
    public async Task List_FiltersByUser_AndShowsRevokedKeysOnlyWhenAsked()
    {
        var (_, keyId, ownerId) = await CreateKeyAsync(CustomWebApplicationFactory.TestUserEmail);
        var client = await AdminClientAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/users/{ownerId}/api-keys/{keyId}")).StatusCode);

        var active = await client.GetFromJsonAsync<List<AdminApiKeyDto>>($"/api/users/api-keys?userId={ownerId}");
        var all = await client.GetFromJsonAsync<List<AdminApiKeyDto>>($"/api/users/api-keys?userId={ownerId}&includeInactive=true");

        Assert.All(active!, k => Assert.Equal(ownerId, k.UserId));
        Assert.DoesNotContain(active!, k => k.Id == keyId);
        Assert.NotNull(Assert.Single(all!, k => k.Id == keyId).RevokedUtc);
    }

    [Fact]
    public async Task Admin_RevokesAUsersKey_AndTheKeyIsRefusedFromThenOn()
    {
        var (token, keyId, ownerId) = await CreateKeyAsync(CustomWebApplicationFactory.TestUserEmail);
        Assert.Equal(HttpStatusCode.OK, (await BearerClient(token).GetAsync("/api/tags")).StatusCode);
        var client = await AdminClientAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/users/{ownerId}/api-keys/{keyId}")).StatusCode);
        // Revoking twice changes nothing.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/users/{ownerId}/api-keys/{keyId}")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await BearerClient(token).GetAsync("/api/tags")).StatusCode);
    }

    [Fact]
    public async Task Revoke_WithAnotherOwner_OrAnUnknownKey_IsNotFound_AndTheKeyStillWorks()
    {
        var (token, keyId, ownerId) = await CreateKeyAsync(CustomWebApplicationFactory.TestUserEmail);
        var client = await AdminClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/users/{Guid.NewGuid()}/api-keys/{keyId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/users/{ownerId}/api-keys/999999")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await BearerClient(token).GetAsync("/api/tags")).StatusCode);
    }

    [Fact]
    public async Task NonAdmin_IsRefused()
    {
        var (_, keyId, ownerId) = await CreateKeyAsync(CustomWebApplicationFactory.TestUserEmail);
        var client = BasicClient(CustomWebApplicationFactory.TestUserEmail, CustomWebApplicationFactory.TestUserPassword);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/users/api-keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/users/{ownerId}/api-keys/{keyId}")).StatusCode);
    }

    [Fact]
    public async Task AdminsReadWriteKey_ListsAndRevokes_AdminsReadOnlyKeyDoesNot()
    {
        var (_, keyId, ownerId) = await CreateKeyAsync(CustomWebApplicationFactory.TestUserEmail);
        var (readOnlyToken, _, _) = await CreateKeyAsync(CustomWebApplicationFactory.AdminUserEmail, ApiKeyScope.ReadOnly);

        var readOnly = BearerClient(readOnlyToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.GetAsync("/api/users/api-keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.DeleteAsync($"/api/users/{ownerId}/api-keys/{keyId}")).StatusCode);

        var readWrite = BearerClient(CustomWebApplicationFactory.AdminKeyToken);
        Assert.Equal(HttpStatusCode.OK, (await readWrite.GetAsync("/api/users/api-keys")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await readWrite.DeleteAsync($"/api/users/{ownerId}/api-keys/{keyId}")).StatusCode);
    }

    private async Task<(string Token, int KeyId, Guid UserId)> CreateKeyAsync(string email, ApiKeyScope keyScope = ApiKeyScope.ReadWrite)
    {
        using var scope = _factory.Services.CreateScope();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var user = await platform.Users.FirstAsync(u => u.Email == email);
        var created = await scope.ServiceProvider.GetRequiredService<IApiKeyService>()
            .Create(user.Id, $"test-{Guid.NewGuid():N}", keyScope, null, CancellationToken.None);

        return (created.Token, created.Key.Id, user.Id);
    }

    /// <summary>An admin who signs in with a password: the seeded admin has only a key.</summary>
    private async Task<HttpClient> AdminClientAsync()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            if (!await platform.Users.AnyAsync(u => u.Email == AdminEmail))
            {
                platform.Users.Add(new User
                {
                    Id = Guid.NewGuid(),
                    Email = AdminEmail,
                    PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(AdminPassword),
                    IsAdmin = true
                });
                await platform.SaveChangesAsync();
            }
        }

        return BasicClient(AdminEmail, AdminPassword);
    }

    private HttpClient BasicClient(string email, string password)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{email}:{password}")));

        return client;
    }

    private HttpClient BearerClient(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }
}
