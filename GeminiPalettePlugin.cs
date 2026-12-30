using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace AutoCadGeminiPanel
{
    public class GeminiCommands
    {
        private static PaletteSet? _paletteSet;

        [CommandMethod("GEMINIPANEL")]
        public void ShowGeminiPanel()
        {
            if (_paletteSet == null)
            {
                _paletteSet = new PaletteSet("Gemini AI Asistan • 2.0")
                {
                    Style = PaletteSetStyles.ShowCloseButton |
                            PaletteSetStyles.ShowAutoHideButton |
                            PaletteSetStyles.ShowPropertiesMenu,
                    Size = new Size(390, 720),
                    MinimumSize = new Size(330, 575),
                    DockEnabled = DockSides.Left | DockSides.Right
                };

                _paletteSet.Add("Asistan", new GeminiPanelControl());
            }

            _paletteSet.Visible = true;
            _paletteSet.KeepFocus = false;
        }
    }

    public class AppConfig
    {
        public string ApiKey { get; set; } = string.Empty;
        public string Model { get; set; } = "gemini-3.5-flash-lite";
        public string Mode { get; set; } = "Otomatik";
    }

    public partial class GeminiPanelControl : UserControl
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
        private readonly string _configPath;
        private readonly StringBuilder _logHistory = new StringBuilder();

        private CancellationTokenSource? _cts;
        private Form? _logForm;
        private TextBox? _txtLogDetail;

        private TextBox _txtApiKey;
        private Button _btnSaveKey;
        private ComboBox _cmbModel;
        private ComboBox _cmbMode;
        private TextBox _txtPrompt;
        private Button _btnSend;
        private Button _btnCancel;
        private TextBox _txtOutput;

        public GeminiPanelControl()
        {
            DoubleBuffered = true;
            Padding = new Padding(6);

            string appDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AutoCadGeminiPanel");
            
            _configPath = Path.Combine(appDir, "config.json");

            var lblKey = new Label { Text = "Gemini API Anahtarı:", Dock = DockStyle.Top, Height = 18 };
            _txtApiKey = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
            _btnSaveKey = new Button { Text = "Ayarları Kaydet", Dock = DockStyle.Top, Height = 26 };
            _btnSaveKey.Click += BtnSaveKey_Click;

            var lblModel = new Label { Text = "Model:", Dock = DockStyle.Top, Height = 18 };
            _cmbModel = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbModel.Items.AddRange(new object[]
            {
                "gemini-3.5-flash-lite",
                "gemini-3.5-flash",
                "gemini-3.8-flash",
                "gemini-flash-latest",
                "gemini-pro-latest"
            });
            _cmbModel.SelectedIndex = 0;

            var lblMode = new Label { Text = "Mod:", Dock = DockStyle.Top, Height = 18 };
            _cmbMode = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbMode.Items.AddRange(new object[] { "Otomatik", "Çizim (LISP)", "Sohbet (Soru)" });
            _cmbMode.SelectedIndex = 0;

            var lblPrompt = new Label { Text = "İstek / Soru (Ctrl+Enter gönderir):", Dock = DockStyle.Top, Height = 18 };
            _txtPrompt = new TextBox { Dock = DockStyle.Top, Multiline = true, Height = 68, ScrollBars = ScrollBars.Vertical };
            _txtPrompt.KeyDown += (_, e) =>
            {
                if (e.Control && e.KeyCode == Keys.Enter && _btnSend?.Enabled == true)
                {
                    e.SuppressKeyPress = true;
                    BtnSend_Click(this, EventArgs.Empty);
                }
            };

            var actionBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 34,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(0, 2, 0, 2)
            };
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70F));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));

            _btnSend = new Button { Text = "Gönder", Dock = DockStyle.Fill };
            _btnSend.Click += BtnSend_Click;

            _btnCancel = new Button { Text = "İptal", Dock = DockStyle.Fill, Enabled = false };
            _btnCancel.Click += BtnCancel_Click;

            actionBar.Controls.Add(_btnSend, 0, 0);
            actionBar.Controls.Add(_btnCancel, 1, 0);

            var outputBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 28,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(0, 2, 0, 2)
            };
            outputBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44F));
            outputBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
            outputBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));

            var lblOutput = new Label { Text = "Son Çıktı:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            var btnClear = new Button { Text = "Temizle", Dock = DockStyle.Fill };
            btnClear.Click += (_, _) => _txtOutput?.Clear();

            var btnLogs = new Button { Text = "Loglar", Dock = DockStyle.Fill };
            btnLogs.Click += BtnLogs_Click;

            outputBar.Controls.Add(lblOutput, 0, 0);
            outputBar.Controls.Add(btnClear, 1, 0);
            outputBar.Controls.Add(btnLogs, 2, 0);

            _txtOutput = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White
            };

            Controls.Add(_txtOutput);
            Controls.Add(outputBar);
            Controls.Add(actionBar);
            Controls.Add(_txtPrompt);
            Controls.Add(lblPrompt);
            Controls.Add(_cmbMode);
            Controls.Add(lblMode);
            refresh.Click += RefreshModels;
            local.Click += Pipe;
            Controls.Add(Row(context,local));
            Controls.Add(Row(refresh,backup));
            Controls.Add(_cmbModel);
            Controls.Add(lblModel);
            Controls.Add(_btnSaveKey);
            Controls.Add(_txtApiKey);
            Controls.Add(lblKey);

            LoadConfig();
        }

        private void RunOnUi(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
                BeginInvoke(action);
            else
                action();
        }

        private void AppendLog(string message, bool updateOutput = false, string? outputText = null)
        {
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
            _logHistory.AppendLine(entry);

            if (_txtLogDetail != null && !_txtLogDetail.IsDisposed)
            {
                _txtLogDetail.AppendText(entry + "\r\n");
                _txtLogDetail.SelectionStart = _txtLogDetail.TextLength;
                _txtLogDetail.ScrollToCaret();
            }

            if (updateOutput)
                _txtOutput.Text = outputText ?? message;

            Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (message.Length<180 && !message.StartsWith("İSTEK") && !message.StartsWith("YANIT")) doc?.Editor?.WriteMessage($"\n[GeminiAI] {message}\n");
        }

        private void BtnLogs_Click(object? sender, EventArgs e)
        {
            if (_logForm != null && !_logForm.IsDisposed)
            {
                _logForm.BringToFront();
                _logForm.Activate();
                return;
            }

            _logForm = new Form
            {
                Text = "Gemini AI - Detaylı Loglar",
                Size = new Size(680, 440),
                StartPosition = FormStartPosition.CenterScreen,
                TopMost = true
            };

            var topBar = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(4) };
            var btnClearLogs = new Button { Text = "Logları Temizle", Dock = DockStyle.Right, Width = 120 };
            btnClearLogs.Click += (_, _) =>
            {
                _logHistory.Clear();
                _txtLogDetail?.Clear();
            };
            topBar.Controls.Add(btnClearLogs);

            _txtLogDetail = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9F),
                BackColor = Color.White,
                Text = _logHistory.ToString()
            };
            _txtLogDetail.SelectionStart = _txtLogDetail.TextLength;
            _txtLogDetail.ScrollToCaret();

            _logForm.Controls.Add(_txtLogDetail);
            _logForm.Controls.Add(topBar);
            _logForm.FormClosed += (_, _) =>
            {
                _logForm = null;
                _txtLogDetail = null;
            };

            _logForm.Show();
        }

        private void LoadConfig()
        {
            if (!File.Exists(_configPath)) return;
            try
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(_configPath));
                if (cfg != null)
                {
                    _txtApiKey.Text = cfg.ApiKey;
                    if (!string.IsNullOrWhiteSpace(cfg.Model))
                        _cmbModel.Text = cfg.Model;
                    if (!string.IsNullOrWhiteSpace(cfg.Mode) && _cmbMode.Items.Contains(cfg.Mode))
                        _cmbMode.SelectedItem = cfg.Mode;
                }
            }
            catch (System.Exception) { _txtOutput.Text="Ayarlar okunamadı. Kaydetmeden önce config.json dosyasını kontrol edin."; }
        }

        private void BtnSaveKey_Click(object? sender, EventArgs e)
        {
            var cfg = new AppConfig
            {
                ApiKey = _txtApiKey.Text.Trim(),
                Model = _cmbModel.Text.Trim(),
                Mode = _cmbMode.SelectedItem?.ToString() ?? "Otomatik"
            };
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
                var tmp=_configPath+"."+Guid.NewGuid()+".tmp";
                File.WriteAllText(tmp,JsonSerializer.Serialize(cfg));
                File.Move(tmp,_configPath,true);
            } catch(System.Exception ex){AppendLog(ex.Message,true);return;}
            AppendLog("Ayarlar kaydedildi.", updateOutput: true);
        }

        private void BtnCancel_Click(object? sender, EventArgs e)
        {
            if (_cts != null && !_cts.IsCancellationRequested)
            {
                _btnCancel.Enabled = false;
                _cts.Cancel();
            }
        }

        private async void BtnSend_Click(object? sender, EventArgs e)
        {
            string apiKey = _txtApiKey.Text.Trim();
            string userText = _txtPrompt.Text.Trim();
            string model = string.IsNullOrWhiteSpace(_cmbModel.Text) ? "gemini-3.5-flash-lite" : _cmbModel.Text.Trim();
            string mode = _cmbMode.SelectedItem?.ToString() ?? "Otomatik";

            if (string.IsNullOrEmpty(apiKey))
            {
                AppendLog("UYARI: Önce API anahtarını girip kaydedin.", updateOutput: true);
                return;
            }
            if (string.IsNullOrEmpty(userText))
            {
                AppendLog("UYARI: İstek veya soru yazın.", updateOutput: true);
                return;
            }

            if(_cts!=null)return;
            var original=AcadApp.DocumentManager.MdiActiveDocument;
            if(context.Checked){
                context.Checked=false;
                try{
                    if(original==null)throw new InvalidOperationException("Çizim açık değil.");
                    string info=Selection(original);
                    if(!Review("Gemini’ye gönderilecek seçim bilgileri", info,"Seçimi gönder"))return;
                    userText+="\n"+info;
                }catch(System.Exception ex){AppendLog(ex.Message,true);return;}
            }
            bool useBackup=backup.Checked;
            Busy(true);
            var cts = new CancellationTokenSource();
            _cts = cts;

            _btnSend.Enabled = false;
            _btnCancel.Enabled = true;
            _btnSend.Text = "Bekleniyor...";
            _txtOutput.Text = $"[{DateTime.Now:HH:mm:ss}] Gönderildi ({model} / {mode})...";
            AppendLog($"İSTEK ({model} / {mode}): {userText}");

            try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                timeout.CancelAfter(180000);
                var result=await PanelLogic.Send(model,useBackup,m=>AskGeminiAsync(apiKey,m,mode,userText,timeout.Token),
                    msg=>RunOnUi(()=>AppendLog(msg,true)),timeout.Token).ConfigureAwait(false);
                RunOnUi(()=>{
                    if(cts.IsCancellationRequested){AppendLog("İptal edildi.",true);return;}
                    try { HandleResponse(result.Text,result.Model,mode,original); }
                    catch(System.Exception ex){AppendLog(ex.Message,true);}
                });
            }
            catch (OperationCanceledException)
            {
                bool byUser = cts.IsCancellationRequested;
                RunOnUi(() => AppendLog(byUser ? "İstek iptal edildi." : "HATA: Zaman aşımı (180 sn).", updateOutput: true));
            }
            catch (System.Exception ex)
            {
                string err = ex.Message.Replace(apiKey,"***");
                RunOnUi(() => AppendLog($"HATA: {err}", updateOutput: true));
            }
            finally
            {
                RunOnUi(() =>
                {
                    Busy(false);
                    _btnCancel.Enabled = false;
                    _btnSend.Text = "Gönder";
                    if (ReferenceEquals(_cts, cts)) _cts = null;
                    cts.Dispose();
                    Invalidate(true);
                    Update();
                });
            }
        }

        private void HandleResponse(string rawResponse, string model, string mode, Document? original)
        {
            if (string.IsNullOrWhiteSpace(rawResponse))
            {
                AppendLog("HATA: Gemini boş yanıt döndürdü.", updateOutput: true);
                return;
            }

            bool executeAsLisp;
            string payloadText = rawResponse.Trim();

            if (mode == "Çizim (LISP)")
            {
                executeAsLisp = true;
                if (payloadText.StartsWith("LISP:", StringComparison.OrdinalIgnoreCase))
                    payloadText = payloadText.Substring(5).Trim();
            }
            else if (mode == "Sohbet (Soru)")
            {
                executeAsLisp = false;
                if (payloadText.StartsWith("SOHBET:", StringComparison.OrdinalIgnoreCase))
                    payloadText = payloadText.Substring(7).Trim();
            }
            else
            {
                if (payloadText.StartsWith("LISP:", StringComparison.OrdinalIgnoreCase))
                {
                    executeAsLisp = true;
                    payloadText = payloadText.Substring(5).Trim();
                }
                else if (payloadText.StartsWith("SOHBET:", StringComparison.OrdinalIgnoreCase))
                {
                    executeAsLisp = false;
                    payloadText = payloadText.Substring(7).Trim();
                }
                else
                {
                    string stripped = StripCodeFence(payloadText);
                    executeAsLisp = stripped.StartsWith("(") && stripped.Contains("command", StringComparison.OrdinalIgnoreCase);
                    payloadText = stripped;
                }
            }

            if (executeAsLisp)
            {
                string execCmd = PrepareSingleLineLisp(payloadText);
                if (string.IsNullOrWhiteSpace(execCmd))
                {
                    AppendLog("HATA: Geçerli LISP kodu çıkarılamadı.", updateOutput: true);
                    return;
                }

                Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc == null || doc != original || !doc.Editor.IsQuiescent)
                {
                    AppendLog("Belge değişti veya etkin komut var. Çizim çalıştırılmadı.", updateOutput: true);
                    return;
                }

                if(!PanelLogic.Balanced(execCmd)||execCmd.Length>2000){
                    AppendLog("Kod eksik, hatalı ya da 2000 karakterden uzun. Çalıştırılmadı.\r\n"+execCmd,true);return;
                }
                if(!Review("LISP • "+Path.GetFileName(doc.Name)+" • "+model,
                    "Bu kod dosyalarınıza ve çizime müdahale edebilir. Tamamını incelemeden çalıştırmayın.\r\n\r\n"+execCmd,"İnceledim, çalıştır")){
                    AppendLog("Çalıştırılmadı.\r\n"+execCmd,true);return;
                }
                if(doc!=AcadApp.DocumentManager.MdiActiveDocument||!doc.Editor.IsQuiescent||_cts?.IsCancellationRequested!=false){
                    AppendLog("İşlem durduruldu. Çizimi kontrol edin.",true);return;
                }
                doc.SendStringToExecute(execCmd + "\n", true, false, true);
                AppendLog($"LISP: {execCmd}", updateOutput: true,
                    outputText: $"[{DateTime.Now:HH:mm:ss}] Çizim gönderildi ({model}):\r\n{execCmd}");
            }
            else
            {
                string cleanChat = payloadText.Replace("\r\n", "\n").Replace("\n", "\r\n");
                AppendLog($"YANIT: {cleanChat}", updateOutput: true, outputText: model+"\r\n"+cleanChat);
            }
        }

        private static string StripCodeFence(string raw)
        {
            string cleaned = raw.Trim();
            if (cleaned.StartsWith("```"))
            {
                int firstNewLine = cleaned.IndexOf('\n');
                if (firstNewLine >= 0)
                    cleaned = cleaned.Substring(firstNewLine + 1);
                int lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
                if (lastFence >= 0)
                    cleaned = cleaned.Substring(0, lastFence);
            }
            return cleaned.Trim();
        }

        private static string PrepareSingleLineLisp(string raw)
        {
            string cleaned = StripCodeFence(raw);
            var sb = new StringBuilder();
            using (var reader = new StringReader(cleaned))
            {
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    bool inString = false;
                    bool escaped = false;
                    var lineSb = new StringBuilder();

                    foreach (char c in line)
                    {
                        if (escaped) { lineSb.Append(c); escaped = false; continue; }
                        if (inString && c == '\\') { lineSb.Append(c); escaped = true; continue; }
                        if (c == '"') { inString = !inString; lineSb.Append(c); continue; }
                        if (!inString && c == ';') break;
                        lineSb.Append(c);
                    }

                    string part = lineSb.ToString().Trim();
                    if (!string.IsNullOrEmpty(part))
                    {
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(part);
                    }
                }
            }

            string flattened = sb.ToString().Trim();
            return string.IsNullOrEmpty(flattened) ? string.Empty : $"(progn {flattened} (princ))";
        }

        private static async Task<string> AskGeminiAsync(string apiKey, string model, string mode, string prompt, CancellationToken ct)
        {
            string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent";

           string systemRule = mode switch
{
    "Çizim (LISP)" =>
        "Sadece saf AutoLISP kodu üret. Açıklama, yorum (;) veya ``` ekleme. " +
        "(defun), getpoint/getreal kullanma. OSMODE 0 yap, çiz, geri yükle. " +
        "İngilizce komut ve '(x y) veya '(x y z) koordinat kullan. " +
        "3D çizimde _SUBTRACT/_UNION/_INTERSECT kullanırsan her objeyi (setq s1 (entlast)) ile ayrı sakla ve HER seçim grubunu \"\" ile kapat: (command \"_SUBTRACT\" s1 \"\" s2 \"\"). " +
        "Aynı objeyi kendisinden çıkarma; gerekmedikçe _SUBTRACT kullanma. Yatay silindirlerde \"_A\" (Axis endpoint) kullan. " +
        "Sonda (command \"_ZOOM\" \"_E\") ekle.",

    "Sohbet (Soru)" =>
        "AutoCAD uzmanısın. Kullanıcının komut/çizim sorusuna kısa, net ve doğrudan uygulanabilir Türkçe yanıt ver.",

    _ =>
        "AutoCAD asistanısın. İstek çizim/düzenleme ise ilk satıra LISP: yazıp devamına SADECE saf AutoLISP kodu üret " +
        "(yorum/markdown/(defun)/getpoint yok; OSMODE 0 yapıp geri yükle; İngilizce komut ve liste koordinat kullan; " +
        "3D'de _SUBTRACT/_UNION için her objeyi (setq s1 (entlast)) ile sakla ve HER seçim grubunu \"\" ile kapat, gerekmedikçe _SUBTRACT kullanma, yatay silindirde \"_A\" kullan; " +
        "sonda (command \"_ZOOM\" \"_E\") ekle). " +
        "İstek soru/bilgi ise ilk satıra SOHBET: yazıp kısa Türkçe cevap ver."
};
            string fullPrompt = $"{systemRule}\nİstek: {prompt}";

            object payload = new
            {
                contents = new[] { new { parts = new[] { new { text = fullPrompt } } } },
                generationConfig = new { thinkingConfig = new { thinkingBudget = 0 } }
            };

            var (ok, statusCode, json) = await PostJsonAsync(apiKey,url, payload, ct).ConfigureAwait(false);

            if (!ok && statusCode == 400 && json.Contains("thinking", StringComparison.OrdinalIgnoreCase))
            {
                object fallback = new
                {
                    contents = new[] { new { parts = new[] { new { text = fullPrompt } } } }
                };
                (ok, statusCode, json) = await PostJsonAsync(apiKey,url, fallback, ct).ConfigureAwait(false);
            }

            if(!ok)throw Error(statusCode);
            return PanelLogic.Read(json);
        }

        private static async Task<(bool Ok, int StatusCode, string Body)> PostJsonAsync(string key,string url, object payload, CancellationToken ct)
        {
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var request=Request(url,key,content);
            using var response = await Http.SendAsync(request,ct).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return (response.IsSuccessStatusCode, (int)response.StatusCode, body);
        }
    }
}

