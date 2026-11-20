using Native85Server.Data;

namespace Native85Server.Runtime;

/// <summary>A database commit awaiting delivery on each owner's connection.
/// Card UI belongs to its live run; inventory reconciliation also survives
/// leaving that run. Neither message grants anything on receipt.</summary>
internal abstract record NativeDungeonPublication;
internal sealed record NativeDungeonCardPublication(NativeDungeonCardCommit Commit) : NativeDungeonPublication;
internal sealed record NativeDungeonPayoutPublication(NativeDungeonClearPaid Payout) : NativeDungeonPublication;
internal sealed record NativeWorldVisibilityPublication(byte[] Body) : NativeDungeonPublication;
internal sealed record NativeMailPublication(int CharacterId) : NativeDungeonPublication;
