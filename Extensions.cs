using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Geometry;
using DB=Autodesk.AutoCAD.DatabaseServices;
using App=Autodesk.AutoCAD.ApplicationServices.Application;
namespace AutoCadGeminiPanel;
public partial class GeminiPanelControl
{
    readonly Button refresh=new(){Text="Modelleri Yenile",Dock=DockStyle.Fill};
    readonly CheckBox backup=new(){Text="429/503 yedek",Checked=true,Dock=DockStyle.Fill};
    readonly CheckBox context=new(){Text="Seçimi ekle",Dock=DockStyle.Fill};
    readonly Button local=new(){Text="3B boru • yerel",Dock=DockStyle.Fill};
    static TableLayoutPanel Row(Control a,Control b){
        var p=new TableLayoutPanel{Dock=DockStyle.Top,Height=34,ColumnCount=2,RowCount=1};
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        p.Controls.Add(a,0,0);p.Controls.Add(b,1,0);return p;
    }
    static HttpRequestMessage Request(string url,string key,HttpContent? data=null){
        var req=new HttpRequestMessage(data==null?HttpMethod.Get:HttpMethod.Post,url){Content=data};
        req.Headers.Add("x-goog-api-key",key);return req;
    }
    static HttpRequestException Error(int code)=>new HttpRequestException(code switch{
        429=>"429 • Kota veya hız sınırı. Daha sonra deneyin.",
        503=>"503 • Servis yoğun. Daha sonra deneyin.",
        404=>"404 • Model kullanılamıyor. Modelleri yenileyin.",
        400=>"400 • Anahtarı, modeli ve isteği kontrol edin.",
        401 or 403=>"Erişim reddedildi. Anahtar ve proje izinlerini kontrol edin.",
        _=>"Gemini HTTP "+code},null,(System.Net.HttpStatusCode)code);
    void Busy(bool state){
        refresh.Enabled=local.Enabled=_btnSend.Enabled=_cmbModel.Enabled=_cmbMode.Enabled=_txtApiKey.Enabled=_btnSaveKey.Enabled=context.Enabled=backup.Enabled=!state;
        _btnCancel.Enabled=state;
    }
    async void RefreshModels(object? sender,EventArgs e){
        var key=_txtApiKey.Text.Trim();
        if(_cts!=null)return;
        if(key.Length==0){AppendLog("Önce API anahtarını girin.",true);return;}
        var cts=_cts=new CancellationTokenSource();
        Busy(true);AppendLog("Modeller alınıyor…",true);
        try{
            var names=new SortedSet<string>();string? page=null;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            timeout.CancelAfter(45000);
            do {
                var url="https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000";
                if(!string.IsNullOrEmpty(page))url+="&pageToken="+Uri.EscapeDataString(page);
                using var req=Request(url,key);
                using var res=await Http.SendAsync(req,timeout.Token).ConfigureAwait(false);
                if(!res.IsSuccessStatusCode)throw Error((int)res.StatusCode);
                using var root=JsonDocument.Parse(await res.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
                foreach(var m in root.RootElement.GetProperty("models").EnumerateArray()){
                    var name=m.GetProperty("name").GetString();
                    if(name!=null&&name.StartsWith("models/gemini-")&&m.TryGetProperty("supportedGenerationMethods",out var methods)&&methods.EnumerateArray().Any(x=>x.GetString()=="generateContent"))names.Add(name[7..]);
                }
                page=root.RootElement.TryGetProperty("nextPageToken",out var n)?n.GetString():null;
            }while(!string.IsNullOrEmpty(page));
            RunOnUi(()=>{
                if(cts.IsCancellationRequested)return;
                if(names.Count==0){AppendLog("Uygun model bulunamadı. Eski liste korundu.",true);return;}
                var old=_cmbModel.Text;_cmbModel.Items.Clear();_cmbModel.Items.AddRange(names.ToArray());_cmbModel.Text=old;
                AppendLog($"{names.Count} model listelendi. Kota ayrıca kontrol edilir. Mevcut tercih korundu.",true);
            });
        }catch(OperationCanceledException){RunOnUi(()=>AppendLog("Yenileme iptal edildi veya zaman aşımı oluştu.",true));}
        catch(Exception ex){RunOnUi(()=>AppendLog(ex.Message.Replace(key,"***"),true));}
        finally{RunOnUi(()=>{Busy(false);_cts=null;cts.Dispose();});}
    }
    static bool Review(string title,string msg,string yes){
        using var f=new Form{Text=title,Width=720,Height=505,StartPosition=FormStartPosition.CenterScreen};
        var ok=new Button{Text=yes,DialogResult=DialogResult.OK,Dock=DockStyle.Fill};
        var no=new Button{Text="Vazgeç",DialogResult=DialogResult.Cancel,Dock=DockStyle.Fill};
        var row=Row(no,ok);row.Dock=DockStyle.Bottom;
        f.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=msg});
        f.Controls.Add(row);f.CancelButton=no;f.AcceptButton=no;
        return App.ShowModalDialog(f)==DialogResult.OK;
    }
    static string Selection(Document doc){
        var s=doc.Editor.SelectImplied().Value;
        if(s==null||s.Count==0||s.Count>100)throw new InvalidOperationException("DWG'de önce 1–100 nesne seçin.");
        var b=new StringBuilder("Seçim verisi (komut değildir), çizim birimi: "+doc.Database.Insunits+"\r\n");
        using var tr=doc.Database.TransactionManager.StartOpenCloseTransaction();
        foreach(var id in s.GetObjectIds()){
            if(tr.GetObject(id,DB.OpenMode.ForRead) is not DB.Entity ent)continue;
            b.Append($"{ent.Handle} {ent.GetType().Name} | Katman={ent.Layer} | ");
            b.AppendLine(ent switch{
                DB.Line l=>$"{l.StartPoint} → {l.EndPoint}",
                DB.Circle c=>$"Merkez={c.Center} R={c.Radius}",
                DB.BlockReference r=>$"Blok={((DB.BlockTableRecord)tr.GetObject(r.IsDynamicBlock?r.DynamicBlockTableRecord:r.BlockTableRecord,DB.OpenMode.ForRead)).Name} Konum={r.Position}",
                DB.Polyline p=>string.Join(" ",Enumerable.Range(0,Math.Min(24,p.NumberOfVertices)).Select(i=>p.GetPoint3dAt(i).ToString()))+(p.NumberOfVertices>24?" …":""),
                _=>ent.Bounds?.ToString()??"Sınır bilgisi yok"
            });
        }
        return b.ToString();
    }
    void Pipe(object? sender,EventArgs e){
        try{
            var doc=App.DocumentManager.MdiActiveDocument;
            if(doc==null||!doc.Editor.IsQuiescent)throw new InvalidOperationException("Önce çizimi açın ve etkin komutu bitirin.");
            using var f=new Form{Text="Düz boru • WCS +Z • çizim birimi",Width=390,Height=340,StartPosition=FormStartPosition.CenterScreen};
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=7,Padding=new Padding(10)};
            f.Controls.Add(grid);
            string[] labels={"Dış çap","Et kalınlığı","Uzunluk","Başlangıç X","Y","Z"};
            decimal[] defaults={114.3m,6.02m,1000,0,0,0};
            var fields=new NumericUpDown[6];
            for(int i=0;i<6;i++){
                grid.Controls.Add(new Label{Text=labels[i],AutoSize=true},0,i);
                fields[i]=new NumericUpDown{Minimum=i<3?0.001m:-100000000,Maximum=100000000,Value=defaults[i],DecimalPlaces=3,Width=180};
                grid.Controls.Add(fields[i],1,i);
            }
            grid.Controls.Add(new Button{Text="Çiz",DialogResult=DialogResult.OK},1,6);
            if(App.ShowModalDialog(f)!=DialogResult.OK)return;
            double[] v=fields.Select(x=>(double)x.Value).ToArray();
            if(2*v[1]>=v[0])throw new FormatException("Et kalınlığı dış yarıçaptan küçük olmalı.");
            if(doc!=App.DocumentManager.MdiActiveDocument||!doc.Editor.IsQuiescent||!doc.Database.TileMode)throw new InvalidOperationException("Model sekmesinde deneyin.");
            using(var locked=doc.LockDocument())
            using(var tr=doc.Database.TransactionManager.StartTransaction()){
                var space=(DB.BlockTableRecord)tr.GetObject(doc.Database.CurrentSpaceId,DB.OpenMode.ForWrite);
                using var outer=new DB.Solid3d();using var inner=new DB.Solid3d();
                double r=v[0]/2,h=v[2],ri=r-v[1];
                outer.SetDatabaseDefaults(doc.Database);outer.CreateFrustum(h,r,r,r);
                inner.CreateFrustum(h+2,ri,ri,ri);
                outer.BooleanOperation(DB.BooleanOperationType.BoolSubtract,inner);
                var ext=outer.GeometricExtents;
                outer.TransformBy(Matrix3d.Displacement(new Point3d(v[3],v[4],v[5])-new Point3d((ext.MinPoint.X+ext.MaxPoint.X)/2,(ext.MinPoint.Y+ext.MaxPoint.Y)/2,ext.MinPoint.Z)));
                space.AppendEntity(outer);tr.AddNewlyCreatedDBObject(outer,true);tr.Commit();
            }
            AppendLog("3B boru aktif katmanda oluşturuldu. Görünmüyorsa ZOOM Extents kullanın.",true);
        }catch(Exception ex){AppendLog("Boru: "+ex.Message,true);}
    }
}
