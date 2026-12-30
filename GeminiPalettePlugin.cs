using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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

                var panelControl = new GeminiPanelControl();
                _paletteSet.Add("Asistan", panelControl);
            }

            _paletteSet.Visible = true;
        }
    }

    public class AppConfig
    {
        public string ApiKey { get; set; } = string.Empty;
        public string Model { get; set; } = "gemini-3.5-flash-lite";
    }

    public class GeminiPanelControl : UserControl
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        private readonly string _configPath;

        private TextBox _txtApiKey;
        private Button _btnSaveKey;
        private ComboBox _cmbModel;
        private TextBox _txtPrompt;
        private Button _btnSend;
        private TextBox _txtLog;

        public GeminiPanelControl()
        {
            Padding = new Padding(6);

            string appDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AutoCadGeminiPanel");
            Directory.CreateDirectory(appDir);
            _configPath = Path.Combine(appDir, "config.json");

            // API Key Alanı
            var lblKey = new Label { Text = "Gemini API Anahtarı (PC'de saklanır):", Dock = DockStyle.Top, Height = 18 };
            _txtApiKey = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
            _btnSaveKey = new Button { Text = "Anahtarı Kaydet", Dock = DockStyle.Top, Height = 26 };
            _btnSaveKey.Click += BtnSaveKey_Click;

            // Model Seçimi
            var lblModel = new Label { Text = "Model:", Dock = DockStyle.Top, Height = 18 };
            _cmbModel = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDown };
            _cmbModel.Items.AddRange(new object[]
            {
                "gemini-3.5-flash-lite",
                "gemini-3.8-flash"
            });
            _cmbModel.SelectedIndex = 0;

            // İstek ve Gönder Alanı
            var lblPrompt = new Label { Text = "AutoCAD Komut İsteği:", Dock = DockStyle.Top, Height = 18 };
            _txtPrompt = new TextBox { Dock = DockStyle.Top, Multiline = true, Height = 65, ScrollBars = ScrollBars.Vertical };
            _btnSend = new Button { Text = "AutoCAD'e Gönder", Dock = DockStyle.Top, Height = 32 };
            _btnSend.Click += BtnSend_Click;

            // Log Alanı
            var lblLog = new Label { Text = "Durum / Çıktı:", Dock = DockStyle.Top, Height = 18 };
            _txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White
            };

            Controls.Add(_txtLog);
            Controls.Add(lblLog);
            Controls.Add(_btnSend);
            Controls.Add(_txtPrompt);
            Controls.Add(lblPrompt);
            Controls.Add(_cmbModel);
            Controls.Add(lblModel);
            Controls.Add(_btnSaveKey);
            Controls.Add(_txtApiKey);
            Controls.Add(lblKey);

            LoadConfig();
        }

        private void Log(string message)
        {
            if (_txtLog.TextLength > 0)
                _txtLog.AppendText("\r\n");

            _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}");
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();

            Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
            doc?.Editor?.WriteMessage($"\n[GeminiAI] {message}\n");
        }

        private void LoadConfig()
        {
            if (!File.Exists(_configPath)) return;
            try
            {
                var json = File.ReadAllText(_configPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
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
            Log("API anahtarı ve model bilgisayara kaydedildi.");
        }

        private async void BtnSend_Click(object? sender, EventArgs e)
        {
            string apiKey = _txtApiKey.Text.Trim();
            string userText = _txtPrompt.Text.Trim();
            string model = string.IsNullOrWhiteSpace(_cmbModel.Text) ? "gemini-3.5-flash-lite" : _cmbModel.Text.Trim();

            if (string.IsNullOrEmpty(apiKey))
            {
                Log("UYARI: Önce Gemini API anahtarını girip kaydedin.");
                return;
            }
            if (string.IsNullOrEmpty(userText))
            {
                Log("UYARI: Çizim isteği yazın.");
                return;
            }

            _btnSend.Enabled = false;
            _btnSend.Text = "Gemini yanıtı bekleniyor...";
            Log($"İstek ({model}): {userText}");

            try
            {
                string rawResponse = await AskGeminiAsync(apiKey, model, userText);
                string execCmd = PrepareSingleLineLisp(rawResponse);

                if (string.IsNullOrWhiteSpace(execCmd))
                {
                    Log("HATA: Gemini boş yanıt döndürdü.");
                    return;
                }

                Log($"Kod: {execCmd}");

                Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    Log("HATA: Açık bir AutoCAD çizimi bulunamadı.");
                    return;
                }

                // Dosya/SECURELOAD ve Cancel sorunu olmadan doğrudan çalıştır
                doc.SendStringToExecute(execCmd + "\n", true, false, true);
                Log("Komut AutoCAD'e gönderildi.");
            }
            catch (System.Exception ex)
            {
                Log($"HATA: {ex.Message}");
            }
            finally
            {
                _btnSend.Enabled = true;
                _btnSend.Text = "AutoCAD'e Gönder";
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
                        if (escaped)
                        {
                            lineSb.Append(c);
                            escaped = false;
                            continue;
                        }

                        if (inString && c == '\\')
                        {
                            lineSb.Append(c);
                            escaped = true;
                            continue;
                        }

                        if (c == '"')
                        {
                            inString = !inString;
                            lineSb.Append(c);
                            continue;
                        }

                        if (!inString && c == ';')
                        {
                            break;
                        }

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
            if (string.IsNullOrEmpty(flattened)) return string.Empty;

            return $"(progn {flattened} (princ))";
        }

        private async Task<string> AskGeminiAsync(string apiKey, string model, string prompt)
        {
            string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={apiKey}";

            string fullPrompt =
                "Sen bir AutoCAD AutoLISP uzmanısın. Kullanıcının isteğini doğrudan AutoCAD'de çizecek geçerli ve hatasız AutoLISP kodu üret.\n" +
                "Kurallar:\n" +
                "1. SADECE saf AutoLISP kodu döndür; açıklama, yorum satırı (;) veya markdown (```) ekleme.\n" +
                "2. (defun ...) veya kullanıcıdan nokta isteyen (getpoint/getreal) fonksiyonları kullanma; kod doğrudan çalışıp çizimi bitirmeli.\n" +
                "3. Başta (setq _oldos (getvar \"OSMODE\")) (setvar \"OSMODE\" 0) ile OSNAP'ı kapat, sonunda (setvar \"OSMODE\" _oldos) ile geri aç.\n" +
                "4. Koordinatları liste olarak ver (örnek: '(0 0), '(100 50)). Komut adlarını İngilizce kullan: \"_LINE\", \"_CIRCLE\", \"_PLINE\", \"_ARC\", \"_RECTANG\", \"_ZOOM\".\n" +
                "5. Çizimin ekranda görünmesi için en sonda (command \"_ZOOM\" \"_E\") çalıştır.\n\n" +
                "Kullanıcı isteği: " + prompt;

            var payload = new
            {
                contents = new[]
                {
                    new { parts = new[] { new { text = fullPrompt } } }
                }
            };

            var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var response = await Http.PostAsync(url, content);
            string json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new System.Exception($"API ({(int)response.StatusCode}): {json}");
            }

            using var doc = JsonDocument.Parse(json);
            return doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString()
                ?.Trim() ?? string.Empty;
        }
    }
}
