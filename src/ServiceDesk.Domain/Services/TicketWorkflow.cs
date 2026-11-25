using ServiceDesk.Domain.Constants;
using S = ServiceDesk.Domain.Constants.TicketStatusCodes;

namespace ServiceDesk.Domain.Services;

/// <summary>
/// The five-step lifecycle (استُلمت → صُنّفت → حلّ أو تحويل → متابعة → إغلاق) as allowed status transitions.
/// Closing is only possible from AwaitingConfirmation (requester confirmation or auto-close).
/// </summary>
public static class TicketWorkflow
{
    private static readonly string[] Working = [S.InProgress, S.Transferred, S.FieldVisit, S.PendingRequester];

    private static readonly Dictionary<string, HashSet<string>> Allowed = new()
    {
        [S.New] = [.. Working, S.AwaitingConfirmation, S.Cancelled],
        [S.InProgress] = [S.Transferred, S.FieldVisit, S.PendingRequester, S.AwaitingConfirmation, S.Cancelled],
        [S.Transferred] = [S.InProgress, S.FieldVisit, S.PendingRequester, S.AwaitingConfirmation, S.Cancelled],
        [S.FieldVisit] = [S.InProgress, S.Transferred, S.PendingRequester, S.AwaitingConfirmation, S.Cancelled],
        [S.PendingRequester] = [S.InProgress, S.Transferred, S.FieldVisit, S.AwaitingConfirmation, S.Cancelled],
        [S.AwaitingConfirmation] = [S.Closed, S.InProgress],
        [S.Closed] = [],
        [S.Cancelled] = [],
    };

    /// <summary>Statuses a technician may set directly; the others have dedicated actions (resolve, confirm, assign...).</summary>
    public static readonly IReadOnlySet<string> ManuallySettable =
        new HashSet<string> { S.InProgress, S.PendingRequester, S.Cancelled };

    public static bool CanTransition(string from, string to) =>
        from != to && Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static bool IsTerminal(string code) => code is S.Closed or S.Cancelled;
}
