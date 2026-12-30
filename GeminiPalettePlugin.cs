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
                _paletteSet = new PaletteSet("Gemini AI Asistan")
                {
                    Size = new Size(360, 620),
                    MinimumSize = new Size(300, 480),
                    DockEnabled = DockSides.Left | DockSides.Right
                };

                _paletteSet.Add("Asistan", new GeminiPanelControl());
            }

            _paletteSet.Visible = true;
        }
    }

    public class AppConfig
    {
        public string ApiKey { get; set; } = string.Empty;
        public string Model { get; set; } = "gemini-3.8-flash";
    }

    public class GeminiPanelControl : UserControl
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
        private TextBox _txtPrompt;
        private Button _btnSend;
        private Button _btnCancel;
        private TextBox _txtOutput;

        public GeminiPanelControl()
        {
            Padding = new Padding(6);

            string appDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AutoCadGeminiPanel");
            Directory.CreateDirectory(appDir);
            _configPath = Path.Combine(appDir, "config.json");

            // API Key
            var lblKey = new Label { Text = "Gemini API Anahtarı:", Dock = DockStyle.Top, Height = 18 };
            _txtApiKey = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
            _btnSaveKey = new Button { Text = "Anahtarı Kaydet", Dock = DockStyle.Top, Height = 26 };
            _btnSaveKey.Click += BtnSaveKey_Click;

            // Model
            var lblModel = new Label { Text = "Model:", Dock = DockStyle.Top, Height = 18 };
            _cmbModel = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbModel.Items.AddRange(new object[]
            {
                "gemini-3.8-flash",
                "gemini-3.5-flash",
                "gemini-3.5-flash-lite",
                "gemini-flash-latest",
                "gemini-pro-latest"
            });
            _cmbModel.SelectedIndex = 0;

            // İstek
            var lblPrompt = new Label { Text = "AutoCAD Komut İsteği:", Dock = DockStyle.Top, Height = 18 };
            _txtPrompt = new TextBox { Dock = DockStyle.Top, Multiline = true, Height = 68, ScrollBars = ScrollBars.Vertical };

            // Gönder + İptal satırı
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

            _btnSend = new Button { Text = "AutoCAD'e Gönder", Dock = DockStyle.Fill };
            _btnSend.Click += BtnSend_Click;

            _btnCancel = new Button { Text = "İptal", Dock = DockStyle.Fill, Enabled = false };
            _btnCancel.Click += BtnCancel_Click;

            actionBar.Controls.Add(_btnSend, 0, 0);
            actionBar.Controls.Add(_btnCancel, 1, 0);

            // Son Çıktı başlık + Temizle + Loglar satırı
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
            btnClear.Click += (_, _) => _txtOutput.Clear();

            var btnLogs = new Button { Text = "Loglar", Dock = DockStyle.Fill };
            btnLogs.Click += BtnLogs_Click;

            outputBar.Controls.Add(lblOutput, 0, 0);
            outputBar.Controls.Add(btnClear, 1, 0);
            outputBar.Controls.Add(btnLogs, 2, 0);

            // Son Çıktı kutusu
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
            Controls.Add(_cmbModel);
            Controls.Add(lblModel);
            Controls.Add(_btnSaveKey);
            Controls.Add(_txtApiKey);
            Controls.Add(lblKey);

            LoadConfig();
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
            {
                _txtOutput.Text = outputText ?? message;
            }

            Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
            doc?.Editor?.WriteMessage($"\n[GeminiAI] {message}\n");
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
                }
            }
            catch { }
        }

        private void BtnSaveKey_Click(object? sender, EventArgs e)
        {
            var cfg = new AppConfig
            {
                ApiKey = _txtApiKey.Text.Trim(),
                Model = _cmbModel.Text.Trim()
            };
            File.WriteAllText(_configPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            AppendLog("API anahtarı ve model kaydedildi.", updateOutput: true);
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
            string model = string.IsNullOrWhiteSpace(_cmbModel.Text) ? "gemini-3.8-flash" : _cmbModel.Text.Trim();

            if (string.IsNullOrEmpty(apiKey))
            {
                AppendLog("UYARI: Önce API anahtarını girip kaydedin.", updateOutput: true);
                return;
            }
            if (string.IsNullOrEmpty(userText))
            {
                AppendLog("UYARI: Çizim isteği yazın.", updateOutput: true);
                return;
            }

            _cts?.Dispose();
            _cts = new CancellationTokenSource();

            _btnSend.Enabled = false;
            _btnCancel.Enabled = true;
            _btnSend.Text = "Bekleniyor...";
            _txtOutput.Text = $"[{DateTime.Now:HH:mm:ss}] İstek gönderildi ({model})...";
            AppendLog($"İSTEK ({model}): {userText}");

            try
            {
                string rawResponse = await AskGeminiAsync(apiKey, model, userText, _cts.Token);
                string execCmd = PrepareSingleLineLisp(rawResponse);

                if (string.IsNullOrWhiteSpace(execCmd))
                {
                    AppendLog("HATA: Gemini boş yanıt döndürdü.", updateOutput: true);
                    return;
                }

                Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    AppendLog("HATA: Açık AutoCAD çizimi yok.", updateOutput: true);
                    return;
                }

                doc.SendStringToExecute(execCmd + "\n", true, false, true);
                AppendLog($"KOD: {execCmd}", updateOutput: true, outputText: $"[{DateTime.Now:HH:mm:ss}] Gönderildi ({model}):\r\n{execCmd}");
            }
            catch (OperationCanceledException)
            {
                string msg = _cts.IsCancellationRequested
                    ? "İstek kullanıcı tarafından iptal edildi."
                    : "HATA: İstek zaman aşımına uğradı (180 sn).";
                AppendLog(msg, updateOutput: true);
            }
            catch (System.Exception ex)
            {
                AppendLog($"HATA: {ex.Message}", updateOutput: true);
            }
            finally
            {
                _btnSend.Enabled = true;
                _btnCancel.Enabled = false;
                _btnSend.Text = "AutoCAD'e Gönder";
                _cts?.Dispose();
                _cts = null;
            }
        }

        private static string PrepareSingleLineLisp(string raw)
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

        private async Task<string> AskGeminiAsync(string apiKey, string model, string prompt, CancellationToken ct)
        {
            string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={apiKey}";
            string fullPrompt =
                "Sadece saf AutoLISP kodu üret. Açıklama, yorum (;) veya ``` ekleme. " +
                "(defun), getpoint/getreal kullanma. OSMODE'u 0 yap, çiz, geri yükle. " +
                "İngilizce komut (_LINE,_CIRCLE,_PLINE,_ARC,_RECTANG,_ZOOM) ve liste koordinat '(x y) kullan. " +
                "Sonda (command \"_ZOOM\" \"_E\") ekle.\nİstek: " + prompt;

            object payloadWithThinking = new
            {
                contents = new[] { new { parts = new[] { new { text = fullPrompt } } } },
                generationConfig = new { thinkingConfig = new { thinkingBudget = 1024 } }
            };

            var (ok, statusCode, json) = await PostJsonAsync(url, payloadWithThinking, ct);

            // Seçilen model thinkingConfig desteklemiyorsa bütçesiz tekrar dene
            if (!ok && statusCode == 400 && json.Contains("thinking", StringComparison.OrdinalIgnoreCase))
            {
                object fallbackPayload = new
                {
                    contents = new[] { new { parts = new[] { new { text = fullPrompt } } } }
                };
                (ok, statusCode, json) = await PostJsonAsync(url, fallbackPayload, ct);
            }

            if (!ok)
                throw new System.Exception($"API ({statusCode}): {json}");

            using var doc = JsonDocument.Parse(json);
            return doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString()
                ?.Trim() ?? string.Empty;
        }

        private static async Task<(bool Ok, int StatusCode, string Body)> PostJsonAsync(string url, object payload, CancellationToken ct)
        {
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(url, content, ct);
            string body = await response.Content.ReadAsStringAsync(ct);
            return (response.IsSuccessStatusCode, (int)response.StatusCode, body);
        }
    }
}
