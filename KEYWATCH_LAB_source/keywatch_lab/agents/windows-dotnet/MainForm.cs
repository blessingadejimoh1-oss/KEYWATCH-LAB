using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KeywatchAgent;

public class MainForm : Form
{
    private readonly TextBox backend = new() { PlaceholderText = "https://your-codespace-8000.app.github.dev" };
    private readonly TextBox invitation = new() { UseSystemPasswordChar = true, PlaceholderText = "One-time enrollment token" };
    private readonly TextBox deviceName = new() { Text = Environment.MachineName };
    private readonly Label status = new() { AutoSize = true, Text = "Not enrolled" };
    private readonly Button enroll = new() { Text = "Enroll this device", AutoSize = true };
    private readonly Button connect = new() { Text = "Connect", AutoSize = true, Enabled = false };
    private readonly Button disconnect = new() { Text = "Disconnect", AutoSize = true, Enabled = false };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 60000 };
    private readonly System.Windows.Forms.Timer supportTimer = new() { Interval = 5000 };
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly string configPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "KEYWATCH LAB", "device.json");

    private DeviceConfig? config;
    private bool busy;
    private bool pollingSupport;
    private string lastPromptedRequestId = "";

    public MainForm()
    {
        Text = "KEYWATCH LAB — Windows Device Agent";
        Width = 540;
        Height = 390;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 1,
            RowCount = 0,
            AutoScroll = true
        };

        layout.Controls.Add(new Label {
            Text = "KEYWATCH LAB",
            Font = new Font("Segoe UI", 19, FontStyle.Bold),
            AutoSize = true
        });
        layout.Controls.Add(new Label {
            Text = "Authorized device support agent",
            AutoSize = true
        });

        AddField(layout, "Backend HTTPS address", backend);
        AddField(layout, "One-time enrollment invitation", invitation);
        AddField(layout, "Device name", deviceName);

        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.Add(enroll);
        buttons.Controls.Add(connect);
        buttons.Controls.Add(disconnect);
        layout.Controls.Add(buttons);

        layout.Controls.Add(new Label {
            Text = "Connection status:",
            Font = new Font("Segoe UI", 10, FontStyle.Bold),
            AutoSize = true
        });
        layout.Controls.Add(status);

        layout.Controls.Add(new Label {
            Text = "This application only checks in with your support server. " +
                   "You can disconnect it at any time.",
            MaximumSize = new Size(460, 0),
            AutoSize = true
        });

        Controls.Add(layout);

        enroll.Click += async (_, _) => await EnrollDevice();
        connect.Click += async (_, _) => await CheckIn();
        disconnect.Click += (_, _) => DisconnectAgent();
        timer.Tick += async (_, _) => await CheckIn();
        supportTimer.Tick += async (_, _) => await PollSupportRequests();

        LoadSavedDevice();
    }

    private static void AddField(
        TableLayoutPanel panel, string label, Control control)
    {
        panel.Controls.Add(new Label { Text = label, AutoSize = true });
        control.Width = 460;
        control.Margin = new Padding(0, 2, 0, 10);
        panel.Controls.Add(control);
    }

    private void LoadSavedDevice()
    {
        try
        {
            if (!File.Exists(configPath)) return;

            config = JsonSerializer.Deserialize<DeviceConfig>(
                File.ReadAllText(configPath));

            if (config == null) return;

            backend.Text = config.BaseUrl;
            deviceName.Text = config.Name;
            status.Text = "Enrolled — disconnected";
            connect.Enabled = true;
        }
        catch
        {
            status.Text = "Saved device configuration could not be read.";
        }
    }

    private async Task EnrollDevice()
    {
        if (busy) return;
        busy = true;
        enroll.Enabled = false;

        try
        {
            var url = backend.Text.Trim().TrimEnd('/');
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Enter your HTTPS backend address.");

            if (string.IsNullOrWhiteSpace(invitation.Text))
                throw new Exception("Enter your enrollment invitation.");

            var payload = new {
                enrollment_token = invitation.Text.Trim(),
                name = deviceName.Text.Trim(),
                platform = "windows",
                agent_version = "1.0.0"
            };

            using var response = await http.PostAsJsonAsync(
                url + "/api/devices/enroll", payload);

            var body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Enrollment failed ({(int)response.StatusCode}): {body}");

            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;

            var id = root.GetProperty("device_id").GetString()!;
            var token = root.GetProperty("device_token").GetString()!;

            // Protect the credential using the current Windows user's DPAPI.
            var protectedToken = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(token),
                null,
                DataProtectionScope.CurrentUser);

            config = new DeviceConfig {
                BaseUrl = url,
                Id = id,
                Name = deviceName.Text.Trim(),
                ProtectedToken = Convert.ToBase64String(protectedToken)
            };

            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            File.WriteAllText(configPath, JsonSerializer.Serialize(config));

            invitation.Clear();
            connect.Enabled = true;
            status.Text = "Enrolled — ready to connect";

            MessageBox.Show(
                "Device enrolled successfully.",
                "KEYWATCH LAB",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            await CheckIn();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Enrollment error",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            busy = false;
            enroll.Enabled = true;
        }
    }

    private string GetDeviceToken()
    {
        if (config == null) throw new Exception("Device is not enrolled.");

        var protectedBytes = Convert.FromBase64String(config.ProtectedToken);
        var bytes = ProtectedData.Unprotect(
            protectedBytes, null, DataProtectionScope.CurrentUser);

        return Encoding.UTF8.GetString(bytes);
    }

    private async Task CheckIn()
    {
        if (busy || config == null) return;
        busy = true;

        try
        {
            status.Text = "Connecting...";

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{config.BaseUrl}/api/devices/{config.Id}/heartbeat");

            request.Headers.Add("X-Device-Token", GetDeviceToken());
            request.Content = JsonContent.Create(new { agent_version = "1.0.0" });

            using var response = await http.SendAsync(request);

            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden ||
                response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                timer.Stop();
                supportTimer.Stop();
                status.Text = "Access denied or device revoked";
                connect.Enabled = false;
                disconnect.Enabled = false;
                return;
            }

            response.EnsureSuccessStatusCode();

            status.Text = "Connected — " + DateTime.Now.ToString("HH:mm:ss");
            timer.Start();
            supportTimer.Start();
            connect.Enabled = false;
            disconnect.Enabled = true;
        }
        catch (Exception ex)
        {
            status.Text = "Connection error: " + ex.Message;
        }
        finally
        {
            busy = false;
        }
    }

    private async Task PollSupportRequests()
    {
        if (pollingSupport || config == null)
            return;

        pollingSupport = true;

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{config.BaseUrl}/api/devices/{config.Id}/support-requests/pending");

            request.Headers.Add("X-Device-Token", GetDeviceToken());

            using var response = await http.SendAsync(request);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized ||
                response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                timer.Stop();
                supportTimer.Stop();
                status.Text = "Device access revoked or denied";
                connect.Enabled = false;
                disconnect.Enabled = false;
                return;
            }

            response.EnsureSuccessStatusCode();

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = json.RootElement;

            if (!root.TryGetProperty("pending", out var pending) ||
                !pending.GetBoolean())
            {
                lastPromptedRequestId = "";
                return;
            }

            var requestId = root.GetProperty("request_id").GetString();

            if (string.IsNullOrWhiteSpace(requestId) ||
                requestId == lastPromptedRequestId)
                return;

            lastPromptedRequestId = requestId;

            var answer = MessageBox.Show(
                this,
                "A support operator is requesting a support session with this device.\n\n" +
                "Approving this request does not start screen sharing. " +
                "You will still need to start sharing explicitly.\n\n" +
                "Do you approve this support request?",
                "KEYWATCH LAB — Support Permission",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            var decision = answer == DialogResult.Yes
                ? "approved"
                : "declined";

            using var decisionResponse = await http.PostAsJsonAsync(
                $"{config.BaseUrl}/api/devices/{config.Id}/support-requests/{requestId}/decision",
                new { decision },
                new System.Text.Json.JsonSerializerOptions());

            if (decisionResponse.IsSuccessStatusCode)
            {
                status.Text = decision == "approved"
                    ? "Support request approved — waiting for owner to start sharing"
                    : "Support request declined";
            }
            else
            {
                status.Text = "Support request could not be submitted; check connection";
            }
        }
        catch (Exception ex)
        {
            status.Text = "Support check error: " + ex.Message;
        }
        finally
        {
            pollingSupport = false;
        }
    }

    private void DisconnectAgent()
    {
        timer.Stop();
        supportTimer.Stop();
        status.Text = "Disconnected by device owner";
        connect.Enabled = true;
        disconnect.Enabled = false;
    }

    private sealed class DeviceConfig
    {
        public string BaseUrl { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string ProtectedToken { get; set; } = "";
    }
}
