using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record TownAreaMoveResult(LoadedCharacter Loaded, byte Error, byte ErrorArea, bool Changed);

internal sealed partial class LocalStore
{
    internal TownAreaMoveResult MoveTownArea(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, TownAreaRequest request, bool pvpChannel)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            var towns = NativeTownCatalog.For(archive).Towns;
            if (!towns.TryGetValue(request.Village, out var destination)
                || !destination.Areas.TryGetValue(request.Area, out var area)
                || !towns.TryGetValue(loaded.State.Village, out var origin) || !origin.Areas.ContainsKey(loaded.State.Area))
                return new(loaded, 21, 0, false);
            if (request.Village == loaded.State.Village && request.Area == loaded.State.Area)
                return new(loaded, 0, 0, false);
            if (request.Direction > 1 || area.Type is "[fishing place]" or "[safe zone against a]" or "[safe zone against b]"
                || request.Village is 7 or 8 or 10)
                return new(loaded, 19, request.Village, false); // specialized area membership is not implemented
            byte error = pvpChannel ? (byte)0 : destination.CheckEntry(loaded);
            if (error != 0) return new(loaded, error, request.Village, false);
            var updated = loaded.State with { Village = request.Village, Area = request.Area,
                X = request.X, Y = request.Y, Direction = request.Direction };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, 0, true);
        }
    }

    internal LoadedCharacter MoveTownPosition(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, TownPositionRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            var towns = NativeTownCatalog.For(archive).Towns;
            if (request.Direction > 1 || !towns.TryGetValue(loaded.State.Village, out var town)
                || !town.Areas.ContainsKey(loaded.State.Area))
                throw new InvalidDataException("当前位置不属于原生 PVF 的城镇区域。");
            var updated = loaded.State with { X = request.X, Y = request.Y, Direction = request.Direction };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return loaded with { State = updated };
        }
    }
}
