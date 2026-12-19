using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace Looplet;

public enum Stage { Waiting, Working, Ready, Sending, Sent, Error, Check }
public record Post(string En="", string Ru="", string EnTags="", string RuTags="", string EnWords="", string RuWords="")
{
    static string Upper(string word) => word.Length==0 ? "" : char.ToUpperInvariant(word[0])+word[1..];
    public static string[] Tags(string raw) => Regex.Matches(raw, @"[\p{L}\p{M}\d_]+")
        .Select(m=>m.Value.Trim('_')).Where(s=>s.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).Select(Upper).ToArray();
    static string Sentence(string s) => string.IsNullOrWhiteSpace(s) ? "" :
        Regex.IsMatch(s.Trim(),@"[.!?…]$") ? s.Trim() : s.Trim()+".";
    static string Words(string custom,string[] tags) => Sentence(string.IsNullOrWhiteSpace(custom)
        ? Upper(string.Join(", ",tags.Select(x=>x.ToLowerInvariant().Replace('_',' ')))) : custom);
    public string Caption()
    {
        var a=Tags(EnTags); var b=Tags(RuTags);
        string hashtags=string.Join(" ",a.Concat(b).Distinct(StringComparer.OrdinalIgnoreCase).Select(x=>"#"+x));
        string body=string.Join(" ",new[]{Sentence(En),Sentence(Ru),Words(EnWords,a),Words(RuWords,b)}.Where(x=>x.Length>0));
        return string.Join(" — ",new[]{hashtags,body}.Where(x=>x.Length>0));
    }
    public bool Valid() => !string.IsNullOrWhiteSpace(En) && !string.IsNullOrWhiteSpace(Ru)
        && Tags(EnTags).Length>0 && Tags(RuTags).Length>0 && Caption().Length<=1024;
}
public record Clip(string Hash,string Name,string File,DateTime Added,Post Post,Stage State=Stage.Waiting,
    string Issue="",long Chat=0,long Message=0,string Remote="")
{
    public bool Matches(string query) => query.Split(' ',StringSplitOptions.RemoveEmptyEntries)
        .All(s=>(Name+" "+Post.Caption()).Contains(s,StringComparison.OrdinalIgnoreCase));
    public Clip Recover() => State switch {
        Stage.Working => this with {State=Stage.Waiting},
        Stage.Sending => this with {State=Stage.Check,Issue="Отправка прервана. Сначала проверьте канал, чтобы не создать дубль."},
        _=>this
    };
}
public record Preferences(string Model="", long Chat=0, string Title="", bool Onboarded=false, bool Paused=false, long Account=0,
    string Prompt="")
{
    public bool CanOpen(bool mediaInstalled) => Onboarded && mediaInstalled;
}
public record Choice(string Name,string Id,string Size,string Advice)
{
    public static readonly Choice[] Models=[
        new("MiniCPM-V 4.6  1B","minicpm-v4.6:1b","1,6 ГБ","8 ГБ ОЗУ  ·  компактная, проверяйте перевод"),
        new("Qwen3.5  2B","qwen3.5:2b-q4_K_M","1,9 ГБ","8 ГБ ОЗУ  ·  CPU или 4 ГБ видеопамяти"),
        new("Qwen3.5  4B","qwen3.5:4b-q4_K_M","3,3 ГБ","16 ГБ ОЗУ  ·  желательно 6–8 ГБ видеопамяти"),
        new("Qwen3.5  9B","qwen3.5:9b-q4_K_M","6,6 ГБ","24–32 ГБ ОЗУ  ·  желательно 12 ГБ видеопамяти")
    ];
    public override string ToString()=>Name+"    /    "+Size;
}

// Use OS SQLite, including winsqlite3 on Windows. Only fixed SQL and bound text values.
public sealed class Library : IDisposable
{
    const string Lib="looplet_sqlite";
    static Library() => NativeLibrary.SetDllImportResolver(typeof(Library).Assembly,(name,asm,paths)=>
        name==Lib ? NativeLibrary.Load(OperatingSystem.IsWindows()?"winsqlite3.dll":"libsqlite3.so.0") : IntPtr.Zero);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path,out nint db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(nint db);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(nint db,[MarshalAs(UnmanagedType.LPUTF8Str)] string sql,int n,out nint stmt,nint tail);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_bind_text(nint stmt,int i,[MarshalAs(UnmanagedType.LPUTF8Str)] string text,int len,nint destructor);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(nint stmt);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(nint stmt);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern nint sqlite3_column_text(nint stmt,int i);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern nint sqlite3_errmsg(nint db);
    readonly nint db;
    bool disposed;
    readonly FileStream guard;
    public string Root {get;}
    public string Media=>Path.Combine(Root,"media");
    public string Cache=>Path.Combine(Root,"preview");
    public Dictionary<string,Clip> Items {get;}=new();
    public Preferences Settings {get;private set;}
    public Library(string root)
    {
        Root=root;
        Directory.CreateDirectory(root);
        if(!OperatingSystem.IsWindows()) File.SetUnixFileMode(root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        guard=File.Open(Path.Combine(root,"lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        Directory.CreateDirectory(Media);Directory.CreateDirectory(Cache);
        Check(sqlite3_open(Path.Combine(root,"library.db"),out db));
        Query("CREATE TABLE IF NOT EXISTS records(id TEXT PRIMARY KEY, body TEXT NOT NULL)");
        Query("CREATE TABLE IF NOT EXISTS saved_gifs(document TEXT PRIMARY KEY, hash TEXT NOT NULL)");
        Settings=JsonSerializer.Deserialize<Preferences>(Query("SELECT body FROM records WHERE id='prefs'").FirstOrDefault()??"{}")!;
        foreach(var json in Query("SELECT body FROM records WHERE id<>'prefs'")){
            var c=JsonSerializer.Deserialize<Clip>(json)!;
            Items[c.Hash]=c;
            if(c.Recover()!=c) Save(c.Recover());
        }
    }
    void Check(int code){if(code!=0) throw new IOException(Marshal.PtrToStringUTF8(sqlite3_errmsg(db))??"SQLite "+code);}
    List<string> Query(string sql,params string[] args){
        ObjectDisposedException.ThrowIf(disposed,this);
        Check(sqlite3_prepare_v2(db,sql,-1,out var stmt,0));
        try{
            for(int i=0;i<args.Length;i++) Check(sqlite3_bind_text(stmt,i+1,args[i],-1,-1));
            List<string> result=[];
            int rc;
            while((rc=sqlite3_step(stmt))==100)result.Add(Marshal.PtrToStringUTF8(sqlite3_column_text(stmt,0))!);
            if(rc!=101)Check(rc);
            return result;
        }finally{sqlite3_finalize(stmt);}
    }
    void Write(string id,object value)=>Query("INSERT OR REPLACE INTO records VALUES(?,?)",id,JsonSerializer.Serialize(value));
    public void Save(Clip c){Write(c.Hash,c);Items[c.Hash]=c;}
    public void Configure(Preferences p){Write("prefs",p);Settings=p;}
    public IEnumerable<string> KnownDocuments(){
        foreach(var pair in Query("SELECT document || ':' || hash FROM saved_gifs")){
            var parts=pair.Split(':');
            if(parts.Length==2&&Items.TryGetValue(parts[1],out var clip)&&File.Exists(clip.File))yield return parts[0];
        }
    }
    public async Task<Clip?> Add(string path,string remote="",long? document=null)
    {
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if(remote!="")ext=".mp4";
        if(ext is not (".gif" or ".mp4")) throw new InvalidDataException("Выберите GIF или MP4.");
        string tmp=Path.Combine(Media,Guid.NewGuid()+".part");
        try{
            string hash;
            await using(var input=File.OpenRead(path))
            await using(var output=File.Create(tmp)){
                if(input.Length==0) throw new InvalidDataException("Пустой файл.");
                await input.CopyToAsync(output);output.Position=0;
                hash=Convert.ToHexString(await SHA256.HashDataAsync(output));
            }
            void Remember(){
                if(document is long id)Query("INSERT OR REPLACE INTO saved_gifs VALUES(?,?)",id.ToString(System.Globalization.CultureInfo.InvariantCulture),hash);
            }
            ObjectDisposedException.ThrowIf(disposed,this);
            if(Items.TryGetValue(hash,out var old)){
                if(!File.Exists(old.File))File.Move(tmp,old.File);
                if(remote!=""&&old.Remote=="")Save(old with{Remote=remote});
                Remember();return null;
            }
            var file=Path.Combine(Media,hash+ext);
            File.Move(tmp,file,true);
            var c=new Clip(hash,Path.GetFileName(path),file,DateTime.UtcNow,new Post(),Remote:remote);
            Save(c);Remember();return c;
        }finally{File.Delete(tmp);}
    }
    public void Dispose(){if(disposed)return;disposed=true;sqlite3_close(db);guard.Dispose();}
}
