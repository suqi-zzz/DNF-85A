using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

/// <summary>A database commit awaiting delivery on each owner's connection.
/// Card UI belongs to its live run; inventory reconciliation also survives
/// leaving that run. Neither message grants anything on receipt.</summary>
internal abstract record NativeDungeonPublication;
internal sealed record NativeTradeInventoryReload(Guid Selection) : NativeDungeonPublication;
internal sealed record NativeScheduleRefresh(Guid Selection) : NativeDungeonPublication;
internal sealed record NativeExpertProgressNotice(Guid Selection,LoadedCharacter Owner,byte[]? Skills,byte[]? Quests) : NativeDungeonPublication
{
    internal static NativeExpertProgressNotice? Create(Guid selection,LoadedCharacter owner,ExpertProgress progress,NativePvfResources resources) =>
        progress switch {
            ExpertProgress.Experience => new(selection,owner,null,null),
            ExpertProgress.Level => new(selection,owner,WorldPackets.Skills(owner,resources.Skills),QuestPackets.AcceptableList(owner,resources.Quests)),
            _ => null
        };
}
internal sealed record NativePvpReturn(Guid Selection, bool SearchAgain) : NativeDungeonPublication;
internal sealed record NativePvpWalletPublication(Guid Selection, uint Token, NativePvpWalletReceipt Wallet, NativePvpGrades Grades) : NativeDungeonPublication;
internal sealed record NativeMatchingPublication(Guid Selection, NotificationType Type, byte[] Body) : NativeDungeonPublication;
internal sealed record NativePvpRoomPublication(Guid Selection, uint Token, NativePacket Packet) : NativeDungeonPublication;
internal sealed record NativeDungeonCardPublication(NativeDungeonCardCommit Commit) : NativeDungeonPublication;
internal sealed record NativeDungeonPayoutPublication(NativeDungeonClearPaid Payout) : NativeDungeonPublication;
internal sealed record NativeWorldVisibilityPublication(byte[] Body) : NativeDungeonPublication;
internal sealed record NativeTownPositionPublication(Guid RecipientVisit, int SourceAccount, Guid SourceVisit,
    NotificationType Type, byte[] Body) : NativeDungeonPublication;
internal sealed record NativeMailPublication(int CharacterId) : NativeDungeonPublication;
internal sealed record NativeLimitedStockChange(Guid Selection, int Product) : NativeDungeonPublication;
internal sealed record NativeUserInfoRequest(Guid TargetSelection, byte Mode, Action<byte[]> Reply) : NativeDungeonPublication;
internal sealed record NativeUserInfoResponse(Guid RecipientSelection, byte[] Body) : NativeDungeonPublication;
