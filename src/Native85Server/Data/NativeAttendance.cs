using System.Globalization;
using System.Numerics;
using System.Text;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    private DateOnly AttendanceDay(DateTimeOffset time) => DateOnly.FromDateTime(
        DateTimeOffset.FromUnixTimeSeconds(_eventSchedule.DayStart(time)).ToOffset(TimeSpan.FromHours(8)).Date);

    private static int CalendarNumber(DateOnly date) => date.Year*10000 + date.Month*100 + date.Day;

    private void AddAttendanceFatigue(SqliteConnection db,SqliteTransaction tx,int account,NativeInGameEvents events,int cost)
    {
        var now = _clock.GetUtcNow();
        if (events.Attendance == null || !LoadEventParameter(db,tx,86,now.ToUnixTimeSeconds()).HasValue) return;
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="""
            INSERT INTO native_attendance_fatigue(account_id,event_day,used) VALUES($id,$day,$cost)
            ON CONFLICT(account_id) DO UPDATE SET event_day=excluded.event_day,
                used=CASE WHEN event_day=excluded.event_day THEN used+excluded.used ELSE excluded.used END
            """;
        cmd.Parameters.AddWithValue("$id",account);
        cmd.Parameters.AddWithValue("$day",CalendarNumber(AttendanceDay(now)));
        cmd.Parameters.AddWithValue("$cost",cost);
        cmd.ExecuteNonQuery();
    }

    internal (byte[] Init,byte[] History) EventPanel(int account, NativeInGameEvents events)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:true);
        var now = _clock.GetUtcNow();
        int today = CalendarNumber(AttendanceDay(now));
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$account",account);
        using var init = new PacketWriter();
        init.I32(today);
        if (events.Attendance is { } attendance && LoadEventParameter(db,tx,86,now.ToUnixTimeSeconds()).HasValue &&
            today >= attendance.Period.Start && today <= attendance.Period.End)
        {
            cmd.CommandText = "SELECT used FROM native_attendance_fatigue WHERE account_id=$account AND event_day=$day";
            cmd.Parameters.AddWithValue("$day",today);
            init.Byte(1);
            init.U16(checked((ushort)attendance.Period.Type));
            init.U16(unchecked((ushort)Convert.ToInt64(cmd.ExecuteScalar())));
        }
        else init.Byte(0);

        cmd.CommandText = "SELECT type,history_1 FROM event_ingame_history WHERE m_id=$account AND type NOT IN (15,16) ORDER BY type";
        var records = new List<(ushort Type,int Value)>();
        using (var rows=cmd.ExecuteReader())
            while(rows.Read())
            {
                int record=rows.GetInt32(0);
                if (events.HasRecord(record)) records.Add((checked((ushort)record),rows.GetInt32(1)));
            }
        using var history=new PacketWriter();
        history.Byte(checked((byte)records.Count));
        foreach(var record in records) { history.U16(record.Type); history.I32(record.Value); }
        tx.Commit();
        return (init.ToArray(),history.ToArray());
    }

    internal (LoadedCharacter? Owner,byte[] Reply,bool Mail,int[] Slots) ClaimAttendance(LocalCharacter role,
        NativePvfResources resources,ushort request,bool inTown,bool trading)
    {
        var now = _clock.GetUtcNow();
        var date = AttendanceDay(now);
        int day = CalendarNumber(date);
        using var packet = new PacketWriter();
        (LoadedCharacter?,byte[],bool,int[]) Reject(byte error)
        {
            packet.Byte(0); packet.Byte(error); packet.U16(request);
            return (null,packet.ToArray(),false,[]);
        }
        if (!inTown) return Reject(99);
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:false);
        var rules=resources.Fatigue.Events.Attendance;
        if (rules == null || !LoadEventParameter(db,tx,86,now.ToUnixTimeSeconds()).HasValue) return Reject(7);
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="SELECT history_1 FROM event_ingame_history WHERE m_id=$id AND type=$record";
        cmd.Parameters.AddWithValue("$id",role.AccountId);
        cmd.Parameters.AddWithValue("$record",rules.Period.Record);
        uint bits=unchecked((uint)Convert.ToInt64(cmd.ExecuteScalar()));
        uint bit=1u << (date.Day-1);
        if ((bits & bit)!=0) return Reject(18);
        if (day<rules.Period.Start || day>rules.Period.End) return Reject(7);
        cmd.CommandText="SELECT used FROM native_attendance_fatigue WHERE account_id=$id AND event_day=$day";
        cmd.Parameters.AddWithValue("$day",day);
        if (Convert.ToInt64(cmd.ExecuteScalar())<rules.Fatigue) return Reject(22);
        var loaded=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var state=loaded.State;
        var changed=new List<int>();
        bool mail=false;
        var strings=NativeScriptStrings.For(resources.Archive);
        byte[] Message(string key,int length)
        {
            var message=strings.Lookup(4,Encoding.UTF8.GetBytes(key),false);
            return message[..Math.Min(length,message.Length)].ToArray();
        }
        bool Deliver((int Item,int Count) reward,string text)
        {
            var (id,count)=rules.JobItems.GetValueOrDefault(role.Job,reward);
            WorldItem? item=null;
            if (rules.Money<=0)
            {
                if (count==0) count=1;
                if (count<0) return false;
                if (id==1)
                {
                    state=state.CreditPaidCoins(count);
                    changed.Add(1);
                    return true;
                }
                var items=NativeItemCatalog.For(resources.Archive);
                if (!items.Contains(id)) return false;
                var definition=items.Get(id);
                if (definition.InventoryCategory is not (1 or 2 or 3 or 4 or 9 or 10) || definition.RandomOption) return false;
                item=NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(definition,count,count);
                if (rules.Direct && !trading && TryInsertPreparedItems(state,[item],items,out var inserted))
                {
                    state=inserted.State;
                    changed.AddRange(inserted.Changed.Select(i=>i.Slot));
                    return true;
                }
            }
            InsertMail(db,tx,role.Id,0,Message(rules.Title,29),Message(text,255),Math.Max(0,rules.Money),
                item is null ? null : item with { Location="mail" },now.ToUnixTimeSeconds(),MailExpiration(now));
            mail=true;
            return true;
        }
        int offset=date.DayNumber-DateOnly.ParseExact(rules.Period.Start.ToString(CultureInfo.InvariantCulture),
            "yyyyMMdd",CultureInfo.InvariantCulture).DayNumber;
        if ((uint)offset<rules.Rewards.Count && !Deliver(rules.Rewards[offset],rules.DailyText)) return Reject(17);
        bits |= bit;
        if (BitOperations.PopCount(bits)==rules.FinalDays && !Deliver(rules.Final,rules.FinalText)) return Reject(17);
        cmd.CommandText="""
            INSERT INTO event_ingame_history(m_id,type,history_1,history_2) VALUES($id,$record,$bits,0)
            ON CONFLICT(m_id,type) DO UPDATE SET history_1=excluded.history_1,history_2=0
            """;
        cmd.Parameters.AddWithValue("$bits",unchecked((int)bits));
        cmd.ExecuteNonQuery();
        if (changed.Count!=0)
        {
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
        }
        packet.Byte(1); packet.U16(request); packet.U32(bits); packet.I32(day);
        tx.Commit();
        return (loaded with { State=state },packet.ToArray(),mail,changed.Distinct().ToArray());
    }
}
