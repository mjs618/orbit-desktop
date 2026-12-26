using System;
using System.Collections.Generic;
using System.IO;

namespace Orbit
{
    internal sealed class SessionState
    {
        public DateTime SinceUtc;
        public Dictionary<string,DateTime> ReadUtc=new Dictionary<string,DateTime>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string,string> Stars=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string,DateTime> RemindUtc=new Dictionary<string,DateTime>(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class SessionStore : ProtectedStore<SessionState>
    {
        const int ReadLimit=2048, StarLimit=100, ReminderLimit=100;

        public SessionStore(string path) : base(path,"Orbit.Sessions.v1","会话状态")
        {
            if (path.Length<3 || path[1]!=':' || (path[2]!='\\' && path[2]!='/'))
                throw new InvalidOperationException("请使用本地绝对文件路径");
        }

        static void CheckTime(DateTime time)
        {
            if (time.Kind!=DateTimeKind.Utc || time.Ticks==0)
                throw new InvalidOperationException("会话时间无效，请使用 UTC 时间");
        }

        static void CheckMap<T>(Dictionary<string,T> map,int limit,string name,Action<T> check)
        {
            if (map==null || map.Count>limit) throw new InvalidOperationException(name+"最多可保存 "+limit+" 条");
            var ids=new HashSet<Guid>();
            foreach (var pair in map) {
                Guid id;
                if (pair.Key.Length!=36 || !Guid.TryParseExact(pair.Key,"D",out id) || id==Guid.Empty || !ids.Add(id))
                    throw new InvalidOperationException("会话编号无效或重复");
                check(pair.Value);
            }
        }

        protected override void Validate(SessionState state)
        {
            if (state==null) throw new InvalidOperationException("缺少会话状态");
            CheckTime(state.SinceUtc);
            CheckMap(state.ReadUtc,ReadLimit,"已读记录",CheckTime);
            CheckMap(state.Stars,StarLimit,"收藏",title=>{
                if (String.IsNullOrWhiteSpace(title) || title.Length>160)
                    throw new InvalidOperationException("收藏标题需要 1 至 160 个字符");
            });
            CheckMap(state.RemindUtc,ReminderLimit,"提醒",CheckTime);
        }

        static DateTime ReadTime(BinaryReader input) { return new DateTime(input.ReadInt64(),DateTimeKind.Utc); }

        static void ReadMap<T>(BinaryReader input,Dictionary<string,T> map,int limit,Func<BinaryReader,T> read)
        {
            int count=input.ReadUInt16();
            if (count>limit) throw new InvalidDataException();
            for (int i=0;i<count;i++) map.Add(input.ReadString(),read(input));
        }

        protected override SessionState Decode(BinaryReader input)
        {
            var state=new SessionState { SinceUtc=ReadTime(input) };
            ReadMap(input,state.ReadUtc,ReadLimit,ReadTime);
            ReadMap(input,state.Stars,StarLimit,r=>r.ReadString());
            ReadMap(input,state.RemindUtc,ReminderLimit,ReadTime);
            return state;
        }

        static void WriteMap<T>(BinaryWriter output,Dictionary<string,T> map,Action<BinaryWriter,T> write)
        {
            output.Write((ushort)map.Count);
            foreach (var pair in map) { output.Write(pair.Key); write(output,pair.Value); }
        }

        protected override void Encode(BinaryWriter output,SessionState state)
        {
            output.Write(state.SinceUtc.Ticks);
            WriteMap(output,state.ReadUtc,(w,t)=>w.Write(t.Ticks));
            WriteMap(output,state.Stars,(w,title)=>w.Write(title));
            WriteMap(output,state.RemindUtc,(w,t)=>w.Write(t.Ticks));
        }
    }
}
