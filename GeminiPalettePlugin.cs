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
                    Size = new Size(340, 560),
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
        public string Model { get; set; } = "gemini-2.5-flash";
    }

    public class GeminiPanelControl : UserControl
    {
        private static readonly HttpClient Http = new HttpClient();
        private readonly string _configPath;

        private TextBox _txtApiKey;
        private Button _btnSaveKey;
        private ComboBox _cmbModel;
        private TextBox _txtPrompt;
        private Button _btnSend;
        private TextBox _txtLog;

        public GeminiPanelControl()
        {
            string appDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AutoCadGeminiPanel");
            Directory.CreateDirectory(appDir);
            _configPath = Path.Combine(appDir, "config.json");

            // API Key Alanı
            var lblKey = new Label { Text = "Gemini API Anahtarı (PC'de saklanır):", Dock = DockStyle.Top, Height = 20 };
            _txtApiKey = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
            _btnSaveKey = new Button { Text = "Anahtarı Kaydet", Dock = DockStyle.Top, Height = 28 };
            _btnSaveKey.Click += BtnSaveKey_Click;

            // Model Seçimi
            var lblModel = new Label { Text = "Model:", Dock = DockStyle.Top, Height = 20 };
            _cmbModel = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbModel.Items.AddRange(new object[] { "gemini-2.5-flash", "gemini-2.5-pro" });
            _cmbModel.SelectedIndex = 0;

            // İstek ve Gönder Alanı
            var lblPrompt = new Label { Text = "AutoCAD Komut İsteği:", Dock = DockStyle.Top, Height = 20 };
            _txtPrompt = new TextBox { Dock = DockStyle.Top, Multiline = true, Height = 75 };
            _btnSend = new Button { Text = "AutoCAD'e Gönder", Dock = DockStyle.Top, Height = 35 };
            _btnSend.Click += BtnSend_Click;

            // Log Alanı
            _txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical
            };

            // Kontrolleri ekle (DockStyle.Top sırası tersten eklenir)
            Controls.Add(_txtLog);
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
                    if (!string.IsNullOrEmpty(cfg.Model) && _cmbModel.Items.Contains(cfg.Model))
                        _cmbModel.SelectedItem = cfg.Model;
                }
            }
            catch { }
        }

        private void BtnSaveKey_Click(object? sender, EventArgs e)
        {
            var cfg = new AppConfig
            {
                ApiKey = _txtApiKey.Text.Trim(),
                Model = _cmbModel.SelectedItem?.ToString() ?? "gemini-2.5-flash"
            };
            File.WriteAllText(_configPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            _txtLog.AppendText("[Sistem] API anahtarı bilgisayara kaydedildi.\r\n");
        }

        private async void BtnSend_Click(object? sender, EventArgs e)
        {
            string apiKey = _txtApiKey.Text.Trim();
            string userText = _txtPrompt.Text.Trim();

            if (string.IsNullOrEmpty(apiKey))
            {
                _txtLog.AppendText("[Uyarı] Önce Gemini API anahtarını girip kaydedin.\r\n");
                return;
            }
            if (string.IsNullOrEmpty(userText)) return;

            _btnSend.Enabled = false;
            _txtLog.AppendText($"Sen: {userText}\r\n");

            try
            {
                string model = _cmbModel.SelectedItem?.ToString() ?? "gemini-2.5-flash";
                string lispCmd = await AskGeminiAsync(apiKey, model, userText);
                _txtLog.AppendText($"Komut: {lispCmd}\r\n\r\n");

                Document? doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    doc.SendStringToExecute(lispCmd + "\n", true, false, false);
                }
            }
            catch (System.Exception ex)
            {
                _txtLog.AppendText($"[Hata] {ex.Message}\r\n\r\n");
            }
            finally
            {
                _btnSend.Enabled = true;
            }
        }

        private async Task<string> AskGeminiAsync(string apiKey, string model, string prompt)
        {
            string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={apiKey}";
            string fullPrompt = "Sadece AutoCAD komut satırında çalışacak tek satırlık AutoLISP kodu üret. Açıklama, markdown veya ``` işareti ekleme. İstek: " + prompt;

            var payload = new
            {
                contents = new[]
                {
                    new { parts = new[] { new { text = fullPrompt } } }
                }
            };

            var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var response = await Http.PostAsync(url, content);
            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync();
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