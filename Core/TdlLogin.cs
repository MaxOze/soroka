using System.Text.RegularExpressions;

namespace Looplet;

public sealed partial class Tdl
{
    // tdl uses two QR modules per terminal row, white modules are filled.
    public static bool[,]? DecodeQr(string text){
        var rows=Regex.Matches(text,@"[█▀▄ ]{29,177}").Select(m=>m.Value).ToList();
        if(rows.Count==0)return null;
        int n=rows[^1].Length;
        if(n%4!=1||rows.Count<(n+1)/2||rows[^1].Any(c=>c!='▀'))return null;
        var block=rows.TakeLast((n+1)/2).ToArray();
        if(block.Any(s=>s.Length!=n)||block[0].Any(c=>c!='█'))return null;
        var pixels=new bool[n,n];
        for(int y=0;y<n;y++)
            for(int x=0;x<n;x++)
                pixels[x,y]=block[y/2][x]==' '||block[y/2][x]==(y%2==0?'▄':'▀');
        return pixels;
    }

    public async Task Login(Action<string> progress,Action<bool[,]> show,Func<Task<string>> password,CancellationToken ct){
        int code=await Run(null,progress,async p=>{
            var buffer=new char[4096];
            string text="";
            while(await p.StandardOutput.ReadAsync(buffer,ct) is int n&&n>0){
                text+=new string(buffer,0,n);
                if(text.Length>32768)text=text[^16384..];
                var clean=Regex.Replace(text,@"\x1b\[[0-?]*[ -/]*[@-~]","");
                if(clean.Contains("2FA Password",StringComparison.OrdinalIgnoreCase)){
                    text="";
                    var value=await password().WaitAsync(ct);
                    if(value.IndexOfAny(['\r','\n','\0'])>=0)throw new IOException("Недопустимый символ в пароле.");
                    await p.StandardInput.WriteAsync((value+"\r").AsMemory(),ct);
                    await p.StandardInput.FlushAsync(ct);
                    progress("Проверяю пароль…");
                }else if(DecodeQr(clean) is {} qr){
                    text="";
                    show(qr);
                }
            }
        },ct);
        if(code!=0)throw new IOException("Не удалось войти в tdl. Проверьте соединение и повторите вход.");
        File.WriteAllText(Marker,"ok");
    }
}