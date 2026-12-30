using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace AutoCadGeminiPanel;
public static class PanelLogic
{
    public static async Task<(string Model,string Text)> Send(string first, bool backup,
        Func<string,Task<string>> call, Action<string> log, CancellationToken token)
    {
        first=first.Trim().Replace("models/","");
        if (!Regex.IsMatch(first,@"^gemini-[a-zA-Z0-9._-]+$"))
            throw new FormatException("Model kodunu Modelleri Yenile listesinden seçin.");
        string[] list=backup ? [first,"gemini-3.5-flash-lite","gemini-3.5-flash"] : [first];
        var models=list.Distinct().ToArray();
        for(int i=0;i<models.Length;i++){
            token.ThrowIfCancellationRequested();
            try { var text=await call(models[i]).ConfigureAwait(false); token.ThrowIfCancellationRequested(); return (models[i],text); }
            catch(HttpRequestException e) when (((int?)e.StatusCode is 429 or 503) && i+1<models.Length){
                log($"{models[i]} • {(int)e.StatusCode.GetValueOrDefault()} → {models[i+1]}");
                await Task.Delay(1000*(i+1),token).ConfigureAwait(false);
            }
        }
        throw new InvalidOperationException();
    }
    public static string Read(string json){
        using var doc=JsonDocument.Parse(json);
        if(!doc.RootElement.TryGetProperty("candidates",out var arr)||arr.GetArrayLength()==0)
            throw new FormatException("Yanıt yok. İstek engellenmiş olabilir.");
        var item=arr[0];
        if(!item.TryGetProperty("finishReason",out var reason)||reason.GetString()!="STOP")
            throw new FormatException("Tamamlanmamış yanıt reddedildi. "+reason.ToString());
        var parts=item.GetProperty("content").GetProperty("parts");
        return string.Concat(parts.EnumerateArray().Where(p=>!(p.TryGetProperty("thought",out var t)&&t.ValueKind==JsonValueKind.True)&&p.TryGetProperty("text",out _)).Select(p=>p.GetProperty("text").GetString())).Trim();
    }
    public static bool Balanced(string s){
        int depth=0; bool quoted=false,esc=false;
        if(!s.StartsWith('(')||!s.EndsWith(')'))return false;
        foreach(char c in s){
            if(char.IsControl(c))return false;
            if(esc){esc=false;continue;}
            if(quoted&&c=='\\'){esc=true;continue;}
            if(!quoted&&depth==0&&c!='('&&c!=' ')return false;
            if(c=='"')quoted=!quoted;
            if(quoted)continue;
            if(c=='(')depth++;
            if(c==')'&&--depth<0)return false;
        }
        return !quoted&&depth==0;
    }
}
