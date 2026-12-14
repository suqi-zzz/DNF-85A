using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeRidable(byte MapX,byte MapY,int Id,int X,int Y,int Team);

internal sealed record NativeRidableTable(int Count,bool Regenerate,NativeRidable[] Candidates)
{
    internal static NativeRidableTable Read(IReadOnlyList<ScriptToken> tokens,ref int cursor,string file)
    {
        int at=cursor;
        int Number()=>at<tokens.Count ? tokens[at++].ScanInt(file) : throw new InvalidDataException(file);
        string Tag()=>at<tokens.Count && tokens[at++] is {Type:5,Text:{ } text} ? text :
            throw new InvalidDataException($"{file} 随机物件标签错误，位置 {at}");
        void Expect(string expected)
        {
            string tag=Tag();
            if(tag!=expected) throw new InvalidDataException($"{file} 随机物件期望 {expected}，实际 {tag}");
        }
        Expect("[select]");int count=Number();
        Expect("[regenerate]");bool regenerate=Number()!=0;
        if(at<tokens.Count && tokens[at].Text=="[minimap icon]") {at++;_=Number();}
        var candidates=new List<NativeRidable>();
        for(string block=Tag();block!="[/randomized object creation]";block=Tag())
        {
            if(block!="[object]") throw new InvalidDataException($"{file} 未知物件段 {block}");
            Expect("[map]");byte mx=checked((byte)Number()), my=checked((byte)Number());
            Expect("[index]");int id=Number();
            Expect("[team]");int team=Tag() switch { "[monster]"=>100,"[neutral]"=>200,"[character]"=>0,
                var bad=>throw new InvalidDataException($"{file} 未知物件阵营 {bad}") };
            Expect("[pos]");int x=Number(),y=Number();
            Expect("[/object]");
            candidates.Add(new(mx,my,id,x,y,team));
        }
        if(count<0 || Math.Min(count,candidates.Count)>255 || count>0 && candidates.Count==0)
            throw new InvalidDataException($"{file} 随机物件数量无效 {count}/{candidates.Count}");
        cursor=at;
        return new(count,regenerate,candidates.ToArray());
    }

    internal NativeRidable[] Select()
    {
        var pool=Candidates.ToList();
        var result=new SortedDictionary<int,NativeRidable>();
        if(Count>=pool.Count)
        {
            // Native full-list assignment copies five fields and leaves the constructor's neutral team.
            foreach(var item in pool) result.TryAdd(item.Id,item with {Team=200});
        }
        else for(int i=0;i<Count;i++)
        {
            for(int j=1;j<pool.Count;j++)
            {
                int k=NativeLibcRandom.Shared.NextInt31()%(j+1);
                (pool[j],pool[k])=(pool[k],pool[j]);
            }
            var item=pool[^1];pool.RemoveAt(pool.Count-1);result.TryAdd(item.Id,item);
        }
        return result.Values.ToArray();
    }
}
