using CertTrack.Application.Abstractions;
using CertTrack.Domain.Auditing;
using CertTrack.Infrastructure.Persistence;

namespace CertTrack.Api.Http;

/// <summary>
/// Reads the acting user from the X-Actor header. Authentication is not part of this service yet;
/// the header only labels audit entries and approval decisions.
/// </summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public const string HeaderName = "X-Actor";
    public const string AnonymousActor = "anonymous";

    public string Name
    {
        get
        {
            var context = httpContextAccessor.HttpContext;
            if (context is null)
            {
                return SystemUser.ActorName;
            }

            var actor = context.Request.Headers[HeaderName].ToString().Trim();
            if (actor.Length == 0)
            {
                return AnonymousActor;
            }

            return actor.Length > AuditEntry.ActorMaxLength ? actor[..AuditEntry.ActorMaxLength] : actor;
        }
    }
}
