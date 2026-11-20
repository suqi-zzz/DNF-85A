using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeCharacterOptionSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        Directory.CreateDirectory(directory); string path = Path.Combine(directory, "native85.db");
        var store = new LocalStore(path);
        var foreign = store.Login("character-option-foreign", 20, 1);
        Check(NativeCharacterOptionPackets.Defaults().All(value => value == 0xff), "native constructor initializes all 512 bytes to 0xff");
        using (var shortSave = new PacketWriter())
        {
            shortSave.U32(2); shortSave.Bytes([0x34, 0x12]); shortSave.Bytes([0xA7, 0xA7]);
            var parsed = NativeCharacterOptionPackets.ReadSave(shortSave.ToArray());
            Check(parsed.Value.AsSpan(0, 2).SequenceEqual(new byte[] { 0x34, 0x12 })
                && parsed.Value.Skip(2).All(value => value == 0xff),
                "short native option request retains constructor defaults in its unreceived suffix and ignores bounded nonzero cipher tail");
        }
        foreach (byte[] malformed in new byte[][] { [], [0, 2, 0], [1, 2, 0, 0], [0, 2, 0, 0, 7] })
        {
            bool rejected = false;
            try { _ = NativeCharacterOptionPackets.ReadSave(malformed); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "invalid size or truncated CharacterOption cannot become a save");
        }
        for (byte job = 0; job < NativeJobIds.Count; job++)
        {
            var account = store.Login($"character-option-{job}", 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"CharOption{job}"), templates[job]) == 0,
                $"create isolated option owner profession {job}");
            var role = store.Characters(account.Id).Single();
            string before = JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, templates[job], archive));
            Check(store.LoadCharacterOption(account.Id, role.Id).All(value => value == 0xff), $"job {job}: missing saved option uses native defaults");
            byte[] options = NativeCharacterOptionPackets.Defaults();
            // Client 153C3D0/153C430 address two 64-short lock lists at byte
            // offsets 256 and 384. Preserve both as options, not skill grants.
            BinaryPrimitives.WriteUInt16LittleEndian(options.AsSpan(256), 221);
            BinaryPrimitives.WriteUInt16LittleEndian(options.AsSpan(384), 222);
            options[9] = job;
            using var request = new PacketWriter(); request.U32(512); request.Bytes(options); request.Bytes([7, 8, 9, 10]);
            var parsed = NativeCharacterOptionPackets.ReadSave(request.ToArray());
            Check(store.SaveCharacterOption(account.Id, role.Id, parsed.Value)
                && !store.SaveCharacterOption(account.Id, role.Id, parsed.Value), $"job {job}: actual option save is replay-safe");
            var reopened = new LocalStore(path);
            byte[] reloaded = reopened.LoadCharacterOption(account.Id, role.Id);
            Check(reloaded.AsSpan().SequenceEqual(options)
                && BinaryPrimitives.ReadUInt16LittleEndian(reloaded.AsSpan(256)) == 221
                && BinaryPrimitives.ReadUInt16LittleEndian(reloaded.AsSpan(384)) == 222,
                $"job {job}: both independent tree lock lists and opaque option bits survive reopen");
            byte[] notice = NativeCharacterOptionPackets.Notification(reloaded);
            Check(notice.Length == 516 && BinaryPrimitives.ReadUInt32LittleEndian(notice) == 512
                && notice.AsSpan(4).SequenceEqual(options), $"job {job}: NOTI390 uses native length plus complete opaque option");
            bool denied = false;
            try { _ = reopened.SaveCharacterOption(foreign.Id, role.Id, NativeCharacterOptionPackets.Defaults()); }
            catch (InvalidDataException) { denied = true; }
            Check(denied && reopened.LoadCharacterOption(account.Id, role.Id).AsSpan().SequenceEqual(options),
                $"job {job}: another account cannot mutate option ownership");
            Check(before == JsonSerializer.Serialize(reopened.LoadCharacter(account.Id, role.Id, templates[job], archive)),
                $"job {job}: lock options never persist temporary tutorial levels, equipment or learned skills");
        }
        Console.WriteLine("PASS native 512-byte CharacterOption defaults/partial reads, two-tree lock persistence, replay/ownership and all-profession preview isolation");
    }

    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native character option selftest failed: " + operation); }
}
