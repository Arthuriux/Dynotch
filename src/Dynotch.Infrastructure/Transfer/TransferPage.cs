using System.Net;
using System.Text.Json;

namespace Dynotch.Infrastructure.Transfer;

/// <summary>Texts of the page the phone opens (the app passes them localized).</summary>
public sealed record TransferPageText(
    string Title,
    string SendHeader,
    string Choose,
    string Waiting,
    string Sending,
    string Sent,
    string Rejected,
    string TooLarge,
    string Failed,
    string FromPcHeader,
    string NoFiles,
    string Download,
    string CodePrompt,
    string CodeButton,
    string CodeWrong,
    string CodeLocked,
    string Expired,
    string MaxSize)
{
    public static TransferPageText English { get; } = new(
        "Dynotch", "Send to the PC", "Choose files", "Waiting for confirmation on the PC…", "Sending…", "Sent", "Rejected on the PC",
        "Too large", "Error", "Files from the PC", "Nothing shared yet", "Download", "Enter the 6-digit code shown on the PC",
        "Continue", "Wrong code", "Too many attempts. Scan the QR code instead.", "This session has expired. Start a new one on the PC.",
        "Max. {0} per file");
}

/// <summary>Self-contained HTML (inline CSS/JS, no external resources) served to the phone.</summary>
internal static class TransferPage
{
    private const string Style = """
        <meta name="viewport" content="width=device-width,initial-scale=1">
        <style>
        :root{color-scheme:dark}body{margin:0;font:16px system-ui,-apple-system,Segoe UI,Roboto,sans-serif;background:#0e0e12;color:#f2f2f5}
        main{max-width:520px;margin:0 auto;padding:24px 18px}h1{font-size:22px;margin:4px 0 18px}h2{font-size:15px;color:#a9a9b3;margin:26px 0 10px}
        .card{background:#1b1b22;border-radius:16px;padding:16px}button,.btn{display:block;width:100%;box-sizing:border-box;border:0;border-radius:12px;
        padding:14px;font:600 16px system-ui;background:#64b5f6;color:#05121e;text-align:center;text-decoration:none}
        .row{display:flex;align-items:center;gap:10px;padding:10px 0;border-top:1px solid #2a2a33}.row:first-child{border-top:0}
        .name{flex:1;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.muted{color:#a9a9b3;font-size:13px}
        .row .btn{width:auto;padding:8px 12px;font-size:14px}progress{width:100%;height:6px}input[type=text]{width:100%;box-sizing:border-box;
        font:600 28px system-ui;letter-spacing:8px;text-align:center;padding:12px;border-radius:12px;border:1px solid #333;background:#15151b;color:#fff;margin-bottom:12px}
        .err{color:#ff7b7b}</style>
        """;

    public static string Message(TransferPageText t, string message) =>
        $"<!doctype html><html><head><meta charset=\"utf-8\">{Style}<title>{E(t.Title)}</title></head><body><main><h1>Dynotch</h1><div class=\"card\">{E(message)}</div></main></body></html>";

    public static string Code(TransferPageText t, bool error, bool locked)
    {
        var body = locked
            ? $"<p class=\"err\">{E(t.CodeLocked)}</p>"
            : $"""
               <form method="post" action="/code">
               <p>{E(t.CodePrompt)}</p>
               <input type="text" name="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" pattern="[0-9]{"{6}"}" required autofocus>
               {(error ? $"<p class=\"err\">{E(t.CodeWrong)}</p>" : string.Empty)}
               <button type="submit">{E(t.CodeButton)}</button></form>
               """;
        return $"<!doctype html><html><head><meta charset=\"utf-8\">{Style}<title>{E(t.Title)}</title></head><body><main><h1>Dynotch</h1><div class=\"card\">{body}</div></main></body></html>";
    }

    public static string Session(TransferPageText t, long maxBytes)
    {
        var texts = JsonSerializer.Serialize(new
        {
            waiting = t.Waiting, sending = t.Sending, sent = t.Sent, rejected = t.Rejected, tooLarge = t.TooLarge,
            failed = t.Failed, noFiles = t.NoFiles, download = t.Download,
        });
        var max = string.Format(System.Globalization.CultureInfo.InvariantCulture, t.MaxSize, Core.Transfer.ByteSize.Format(maxBytes));
        return $$$"""
            <!doctype html><html><head><meta charset="utf-8">{{{Style}}}<title>{{{E(t.Title)}}}</title></head><body><main>
            <h1>Dynotch</h1>
            <h2>{{{E(t.SendHeader)}}}</h2>
            <div class="card"><label class="btn" for="pick">{{{E(t.Choose)}}}</label><input id="pick" type="file" multiple hidden>
            <p class="muted">{{{E(max)}}}</p><div id="up"></div></div>
            <h2>{{{E(t.FromPcHeader)}}}</h2>
            <div class="card" id="files"></div>
            </main><script>
            const T={{{texts}}};const MAX={{{maxBytes}}};
            const fmt=b=>b>=1073741824?(b/1073741824).toFixed(1)+' GB':b>=1048576?(b/1048576).toFixed(1)+' MB':b>=1024?Math.round(b/1024)+' KB':b+' B';
            function el(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined)e.textContent=text;return e;}
            async function upload(file){
              const row=el('div','row');const info=el('div','name');const name=el('div','',file.name);const st=el('div','muted',T.waiting);
              const bar=el('progress');bar.max=1;bar.value=0;info.append(name,st,bar);row.append(info);document.getElementById('up').append(row);
              if(file.size>MAX){st.textContent=T.tooLarge;st.className='err';bar.remove();return;}
              await new Promise(done=>{const x=new XMLHttpRequest();x.open('PUT','api/upload?name='+encodeURIComponent(file.name));
                x.upload.onprogress=e=>{if(e.lengthComputable){st.textContent=T.sending;bar.value=e.loaded/e.total;}};
                x.onload=()=>{st.textContent=x.status==200?T.sent:x.status==403?T.rejected:x.status==413?T.tooLarge:T.failed;
                  if(x.status!=200)st.className='err';bar.remove();done();};
                x.onerror=()=>{st.textContent=T.failed;st.className='err';done();};x.send(file);});
            }
            document.getElementById('pick').onchange=async e=>{for(const f of e.target.files){await upload(f);}e.target.value='';};
            async function refresh(){try{const r=await fetch('api/files',{cache:'no-store'});if(!r.ok)return;const list=await r.json();
              const box=document.getElementById('files');box.replaceChildren();
              if(!list.length){box.append(el('div','muted',T.noFiles));return;}
              for(const f of list){const row=el('div','row');const info=el('div','name');info.append(el('div','',f.name),el('div','muted',fmt(f.size)));
                const a=el('a','btn',T.download);a.href='api/files/'+encodeURIComponent(f.id);a.setAttribute('download',f.name);row.append(info,a);box.append(row);}
            }catch(e){}}
            refresh();setInterval(refresh,4000);
            </script></body></html>
            """;
    }

    private static string E(string text) => WebUtility.HtmlEncode(text);
}
