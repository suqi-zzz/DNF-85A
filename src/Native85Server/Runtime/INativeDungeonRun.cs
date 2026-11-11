using Native85Server.Data;

namespace Native85Server.Runtime;

internal interface INativeDungeonRun
{
    Guid InstanceId { get; }
    TutorialScene Scene { get; }
    NativeDungeonClock Clock { get; }
    bool ClearNotificationSent { get; }
}
