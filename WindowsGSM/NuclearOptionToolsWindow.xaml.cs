using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MahApps.Metro.Controls;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions;
using WindowsGSM.Functions.NuclearOption;
using WindowsGSM.GameServer;

namespace WindowsGSM
{
    public partial class NuclearOptionToolsWindow : MetroWindow
    {
        private readonly string _serverId;
        private readonly List<FieldEditor> _editors = new List<FieldEditor>();
        private readonly ObservableCollection<MissionRow> _missions = new ObservableCollection<MissionRow>();
        private readonly ObservableCollection<NoPlayerRow> _players = new ObservableCollection<NoPlayerRow>();
        private JObject _config;

        public string ServerId { get { return _serverId; } }

        public NuclearOptionToolsWindow(string serverId, string serverName)
        {
            _serverId = serverId;
            InitializeComponent();
            Title = "Nuclear Option Tools - " + serverName;
            MissionGrid.ItemsSource = _missions;
            PlayerGrid.ItemsSource = _players;
            LoadAll();
        }

        private void LoadAll()
        {
            try
            {
                _config = NuclearOptionConfig.Load(_serverId);
                if (_config == null)
                {
                    var created = new NUCLEAROPTION(new ServerConfig(_serverId));
                    created.CreateServerCFG();
                    _config = NuclearOptionConfig.Load(_serverId);
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not read DedicatedServerConfig.json. " + ex.Message;
                _config = new JObject();
            }

            if (_config == null)
            {
                _config = new JObject();
                StatusText.Text = "DedicatedServerConfig.json is missing.";
            }

            BuildSettings();
            LoadMissions();
            LoadBans();
        }

        private void BuildSettings()
        {
            SettingsHost.Children.Clear();
            _editors.Clear();
            AddGroup("Server");
            AddText("ServerName", "Server name", "The name players see in the server list.", false);
            AddText("Password", "Password", "Leave blank for a public server. Stock is no password.", true);
            AddText("MaxPlayers", "Player slots", "Stock is 16. Above 16 the in-game list shows a performance warning.", false, "int");
            AddText("GamePort", "Game port", "UDP. The next server should be at least 3 ports higher so the query and remote ports do not collide.", false, "int");
            AddText("QueryPort", "Query port", "UDP, normally the game port plus 1. The server browser uses this.", false, "int");
            AddText("MissionDirectory", "Mission folder", "Absolute path for User missions. Stock for a WindowsGSM server is that server's own missions folder.", false);

            AddGroup("Server flags");
            AddBool("ModdedServer", "Modded server", "Shows the server as modded in the list. Turns on by itself when a server or unlabeled NOMM mod is installed.");
            AddBool("Hidden", "Hidden", "Hides the server from the public list. Stock is visible.");
            AddBool("DisableErrorKick", "Keep players who hit an error", "Stock is off, so the server kicks a player whose client errors. On keeps them.");

            AddGroup("Timing");
            AddText("NoPlayerStopTime", "Stop when empty (seconds)", "How long an empty server waits before it stops the mission. Stock is 30.", true, "number");
            AddText("PostMissionDelay", "Pause between missions (seconds)", "Stock is 30.", true, "number");
            AddChoice("RotationType", "Mission order", "How the mission list advances. Stock is Sequence.", new[]
            {
                new Choice("0", "Sequence"),
                new Choice("1", "Pure random"),
                new Choice("2", "Random queue")
            });

            AddGroup("Vote kick");
            AddBool("VoteKick.Enabled", "Vote kick", "Stock is on. A passed vote blocks that player until the next mission.");
            AddText("VoteKick.PassRatio", "Pass ratio", "Share of votes required. Stock is 0.6.", true, "number");
            AddText("VoteKick.MinVotes", "Minimum votes", "Stock is 3.", true, "int");
            AddText("VoteKick.AutoBanThreshold", "Auto-ban after this many vote kicks", "Stock is 3. The ban is then permanent.", true, "int");
            AddText("VoteKick.VoteDuration", "Vote length (seconds)", "Stock is 45.", true, "number");
            AddText("VoteKick.ResolutionDisplayTime", "Result display (seconds)", "How long the result stays on screen. Stock is 20.", true, "number");
            AddText("VoteKick.NewVoteLockout", "Lockout after a vote (seconds)", "Nobody can start another vote during this time. Stock is 10.", true, "number");
            AddText("VoteKick.RequesterCooldown", "Requester cooldown (seconds)", "How long the player who called a vote must wait. Stock is 300.", true, "number");
            PaintStock();
        }

        private void AddGroup(string title)
        {
            SettingsHost.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 12, 0, 4)
            });
        }

        private void AddText(string path, string label, string help, bool trackStock, string kind = "text")
        {
            var box = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Text = Shown(path) };
            box.TextChanged += (sender, args) => PaintStock();
            AddRow(path, label, help, trackStock, kind, box, null, null);
        }

        private void AddBool(string path, string label, string help)
        {
            var box = new CheckBox { Content = label, IsChecked = string.Equals(Shown(path), "true", StringComparison.OrdinalIgnoreCase), Margin = new Thickness(0, 4, 0, 0) };
            box.Checked += (sender, args) => PaintStock();
            box.Unchecked += (sender, args) => PaintStock();
            var helpBlock = new TextBlock { Text = help, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 0, 0, 6) };
            var panel = new StackPanel();
            panel.Children.Add(box);
            panel.Children.Add(helpBlock);
            SettingsHost.Children.Add(panel);
            _editors.Add(new FieldEditor
            {
                Path = path,
                Kind = "bool",
                TrackStock = true,
                Label = null,
                Check = box,
                Help = helpBlock,
                Panel = panel,
                Search = label + " " + help
            });
        }

        private void AddChoice(string path, string label, string help, Choice[] choices)
        {
            var combo = new ComboBox { Height = 26, DisplayMemberPath = "Label", SelectedValuePath = "Value" };
            foreach (Choice choice in choices)
            {
                combo.Items.Add(choice);
            }

            string current = Shown(path);
            combo.SelectedValue = current;
            if (combo.SelectedValue == null && combo.Items.Count > 0)
            {
                combo.SelectedIndex = 0;
            }

            combo.SelectionChanged += (sender, args) => PaintStock();
            AddRow(path, label, help, true, "choice", null, combo, null);
        }

        private void AddRow(string path, string label, string help, bool trackStock, string kind, TextBox text, ComboBox choice, CheckBox check)
        {
            var title = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold };
            var helpBlock = new TextBlock { Text = help, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
            var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            panel.Children.Add(title);
            panel.Children.Add(helpBlock);
            if (text != null)
            {
                panel.Children.Add(text);
            }

            if (choice != null)
            {
                panel.Children.Add(choice);
            }

            SettingsHost.Children.Add(panel);
            _editors.Add(new FieldEditor
            {
                Path = path,
                Kind = kind,
                TrackStock = trackStock,
                Label = title,
                Text = text,
                Choice = choice,
                Check = check,
                Help = helpBlock,
                Panel = panel,
                Search = label + " " + help
            });
        }

        private string Shown(string path)
        {
            if (path == "GamePort")
            {
                return PortValue("Port", "7777");
            }

            if (path == "QueryPort")
            {
                return PortValue("QueryPort", "7778");
            }

            string value = NuclearOptionConfig.Read(_config, path);
            if (string.IsNullOrEmpty(value))
            {
                string stock = NuclearOptionConfig.Stock(path);
                return stock ?? string.Empty;
            }

            return value;
        }

        private string PortValue(string name, string fallback)
        {
            JObject port = _config[name] as JObject;
            if (port == null || port["Value"] == null)
            {
                ServerConfig meta = new ServerConfig(_serverId);
                if (name == "Port" && !string.IsNullOrWhiteSpace(meta.ServerPort))
                {
                    return meta.ServerPort;
                }

                if (name == "QueryPort" && !string.IsNullOrWhiteSpace(meta.ServerQueryPort))
                {
                    return meta.ServerQueryPort;
                }

                return fallback;
            }

            return port["Value"].ToString();
        }

        private void PaintStock()
        {
            Brush accent = TryFindResource("MahApps.Brushes.Accent") as Brush ?? Brushes.Orange;
            Brush normal = TryFindResource("MahApps.Brushes.Text") as Brush ?? Brushes.White;
            foreach (FieldEditor editor in _editors)
            {
                if (!editor.TrackStock || editor.Label == null && editor.Check == null)
                {
                    continue;
                }

                bool stock = NuclearOptionConfig.SameAsStock(editor.Path, editor.Value());
                if (editor.Label != null)
                {
                    editor.Label.Foreground = stock ? normal : accent;
                }

                if (editor.Check != null)
                {
                    editor.Check.Foreground = stock ? normal : accent;
                }
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string needle = (SearchBox.Text ?? string.Empty).Trim();
            foreach (FieldEditor editor in _editors)
            {
                bool show = needle.Length == 0 || editor.Search.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
                editor.Panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            LoadAll();
            StatusText.Text = "Reloaded from DedicatedServerConfig.json.";
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            if (_config == null)
            {
                return;
            }

            NuclearOptionConfig.ResetGameplay(_config);
            NuclearOptionConfig.Save(_serverId, _config);
            LoadAll();
            StatusText.Text = "Gameplay settings are back to stock. The name, ports, slots, mission list, and ban file were kept.";
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                foreach (FieldEditor editor in _editors)
                {
                    if (editor.Path == "GamePort" || editor.Path == "QueryPort")
                    {
                        continue;
                    }

                    string raw = editor.Value();
                    string kind = editor.Kind == "choice" ? "int" : editor.Kind;
                    if ((kind == "int" || kind == "number") && raw.Length == 0)
                    {
                        raw = NuclearOptionConfig.Stock(editor.Path) ?? "0";
                    }

                    if (editor.Path == "MissionDirectory" && raw.Length == 0)
                    {
                        raw = NuclearOptionConfig.MissionFolder(_serverId).Replace('\\', '/');
                    }

                    NuclearOptionConfig.Write(_config, editor.Path, raw, kind);
                }

                int gamePort = ReadPort(ValueOf("GamePort"), 7777);
                int queryPort = ReadPort(ValueOf("QueryPort"), gamePort + 1);
                NuclearOptionConfig.WritePort(_config, "Port", gamePort);
                NuclearOptionConfig.WritePort(_config, "QueryPort", queryPort);
                NuclearOptionConfig.Save(_serverId, _config);

                string name = ValueOf("ServerName");
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerName, name);
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerPort, gamePort.ToString(CultureInfo.InvariantCulture));
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerQueryPort, queryPort.ToString(CultureInfo.InvariantCulture));
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMaxPlayer, ValueOf("MaxPlayers"));
                SyncMapFromFirstMission();
                RefreshServerRow(name, gamePort.ToString(CultureInfo.InvariantCulture), queryPort.ToString(CultureInfo.InvariantCulture), ValueOf("MaxPlayers"));
                StatusText.Text = "Saved. A running server uses these settings after Reload config, or the next start. Ports were written with the override on, so this server does not fall back to 7777.";
                PaintStock();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not save. " + ex.Message;
            }
        }

        private void LoadMissions()
        {
            _missions.Clear();
            JArray rotation = _config["MissionRotation"] as JArray;
            if (rotation == null)
            {
                return;
            }

            foreach (JToken token in rotation)
            {
                JObject item = token as JObject;
                if (item == null)
                {
                    continue;
                }

                JObject key = item["Key"] as JObject;
                _missions.Add(new MissionRow
                {
                    Group = key == null ? "BuiltIn" : (string)key["Group"] ?? "BuiltIn",
                    Name = key == null ? string.Empty : (string)key["Name"] ?? string.Empty,
                    MaxSeconds = item["MaxTime"] == null ? "7200" : item["MaxTime"].ToString()
                });
            }
        }

        private void AddMission_Click(object sender, RoutedEventArgs e)
        {
            _missions.Add(new MissionRow { Group = "BuiltIn", Name = string.Empty, MaxSeconds = "7200" });
        }

        private void RemoveMission_Click(object sender, RoutedEventArgs e)
        {
            MissionRow row = MissionGrid.SelectedItem as MissionRow;
            if (row != null)
            {
                _missions.Remove(row);
            }
        }

        private void MoveMissionUp_Click(object sender, RoutedEventArgs e)
        {
            MoveMission(-1);
        }

        private void MoveMissionDown_Click(object sender, RoutedEventArgs e)
        {
            MoveMission(1);
        }

        private void MoveMission(int delta)
        {
            int index = MissionGrid.SelectedIndex;
            int next = index + delta;
            if (index < 0 || next < 0 || next >= _missions.Count)
            {
                return;
            }

            MissionRow row = _missions[index];
            _missions.Move(index, next);
            MissionGrid.SelectedIndex = next;
            MissionGrid.ScrollIntoView(row);
        }

        private void SaveMissions_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var rotation = new JArray();
                foreach (MissionRow row in _missions)
                {
                    string group = (row.Group ?? string.Empty).Trim();
                    string name = (row.Name ?? string.Empty).Trim();
                    if (name.Length == 0)
                    {
                        StatusText.Text = "Every mission needs a name.";
                        return;
                    }

                    if (group != "BuiltIn" && group != "Default" && group != "Tutorial" && group != "User" && group != "Workshop")
                    {
                        StatusText.Text = "Mission group must be BuiltIn, Default, Tutorial, User, or Workshop.";
                        return;
                    }

                    double seconds;
                    if (!double.TryParse(row.MaxSeconds, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || seconds <= 0)
                    {
                        StatusText.Text = "Max seconds has to be a number above 0. Stock is 7200.";
                        return;
                    }

                    rotation.Add(new JObject
                    {
                        ["Key"] = new JObject
                        {
                            ["Group"] = group,
                            ["Name"] = name
                        },
                        ["MaxTime"] = seconds
                    });
                }

                _config["MissionRotation"] = rotation;
                NuclearOptionConfig.Save(_serverId, _config);
                SyncMapFromFirstMission();
                StatusText.Text = "Mission list saved. A running server uses it after Reload config, or the next start.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not save the mission list. " + ex.Message;
            }
        }

        private void LoadBans()
        {
            string path = NuclearOptionConfig.BanFile(_serverId);
            BanBox.Text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }

        private void SaveBans_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = NuclearOptionConfig.BanFile(_serverId);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var lines = new List<string>();
                foreach (string line in (BanBox.Text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string id = line.Trim();
                    if (id.Length > 0 && !id.StartsWith("#", StringComparison.Ordinal))
                    {
                        lines.Add(id);
                    }
                }

                File.WriteAllText(path, string.Join(Environment.NewLine, lines) + (lines.Count > 0 ? Environment.NewLine : string.Empty));
                JArray paths = _config["BanListPaths"] as JArray;
                if (paths == null)
                {
                    paths = new JArray();
                    _config["BanListPaths"] = paths;
                }

                bool listed = false;
                foreach (JToken token in paths)
                {
                    if (string.Equals(token.ToString(), "ban_list.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        listed = true;
                        break;
                    }
                }

                if (!listed)
                {
                    paths.Add("ban_list.txt");
                    NuclearOptionConfig.Save(_serverId, _config);
                }

                StatusText.Text = "Ban file saved with " + lines.Count.ToString(CultureInfo.InvariantCulture) + " Steam IDs.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not save the ban file. " + ex.Message;
            }
        }

        private async void Players_Click(object sender, RoutedEventArgs e)
        {
            RemoteReply reply = await Send("get-player-list");
            _players.Clear();
            if (reply == null || !reply.Ok)
            {
                return;
            }

            try
            {
                JObject body = JObject.Parse(reply.Body);
                JArray players = body["Players"] as JArray;
                if (players == null)
                {
                    return;
                }

                foreach (JToken token in players)
                {
                    _players.Add(new NoPlayerRow
                    {
                        SteamId = (string)token["steamId"] ?? string.Empty,
                        Faction = (string)token["faction"] ?? string.Empty
                    });
                }
            }
            catch (Exception ex)
            {
                CommandOutput.Text = "The player list was not readable. " + ex.Message;
            }
        }

        private async void Mission_Click(object sender, RoutedEventArgs e)
        {
            await Send("get-mission");
        }

        private async void ReloadConfig_Click(object sender, RoutedEventArgs e)
        {
            await Send("reload-config");
        }

        private async void ReloadBans_Click(object sender, RoutedEventArgs e)
        {
            await Send("banlist-reload");
        }

        private async void Say_Click(object sender, RoutedEventArgs e)
        {
            string message = (SayBox.Text ?? string.Empty).Trim();
            if (message.Length == 0)
            {
                CommandOutput.Text = "Type a message first.";
                return;
            }

            await Send("send-chat-message", message);
        }

        private async void Kick_Click(object sender, RoutedEventArgs e)
        {
            string id = SelectedSteamId();
            if (id.Length == 0)
            {
                CommandOutput.Text = "Select a player or type a Steam ID.";
                return;
            }

            await Send("kick-player", id);
        }

        private async void Ban_Click(object sender, RoutedEventArgs e)
        {
            string id = SelectedSteamId();
            if (id.Length == 0)
            {
                CommandOutput.Text = "Select a player or type a Steam ID.";
                return;
            }

            string reason = (ReasonBox.Text ?? string.Empty).Trim();
            RemoteReply reply = reason.Length == 0
                ? await Send("banlist-add", id)
                : await Send("banlist-add", id, reason);
            if (reply != null && reply.Ok)
            {
                LoadBans();
            }
        }

        private async void Unban_Click(object sender, RoutedEventArgs e)
        {
            string id = SelectedSteamId();
            if (id.Length == 0)
            {
                CommandOutput.Text = "Select a player or type a Steam ID.";
                return;
            }

            RemoteReply reply = await Send("banlist-remove", id);
            if (reply != null && reply.Ok)
            {
                LoadBans();
            }
        }

        private async void SetNextMission_Click(object sender, RoutedEventArgs e)
        {
            MissionRow row = MissionGrid.SelectedItem as MissionRow;
            if (row == null || string.IsNullOrWhiteSpace(row.Name))
            {
                CommandOutput.Text = "Select a mission on the Missions tab first. This does not change the saved list. It only chooses what loads after the current mission.";
                return;
            }

            await Send("set-next-mission", row.Group ?? "BuiltIn", row.Name.Trim(), string.IsNullOrWhiteSpace(row.MaxSeconds) ? "7200" : row.MaxSeconds.Trim());
        }

        private async void ClearNextMission_Click(object sender, RoutedEventArgs e)
        {
            await Send("clear-next-mission");
        }

        private void PlayerGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            NoPlayerRow row = PlayerGrid.SelectedItem as NoPlayerRow;
            if (row != null)
            {
                SteamIdBox.Text = row.SteamId;
            }
        }

        private string SelectedSteamId()
        {
            string typed = (SteamIdBox.Text ?? string.Empty).Trim();
            if (typed.Length > 0)
            {
                return typed;
            }

            NoPlayerRow row = PlayerGrid.SelectedItem as NoPlayerRow;
            return row == null ? string.Empty : (row.SteamId ?? string.Empty).Trim();
        }

        private async Task<RemoteReply> Send(string name, params string[] arguments)
        {
            CommandOutput.Text = "Sending " + name + "...";
            try
            {
                ServerConfig meta = new ServerConfig(_serverId);
                int port = NuclearOptionRemote.PortFor(meta.ServerPort);
                RemoteReply reply = await NuclearOptionRemote.SendAsync(port, name, arguments);
                CommandOutput.Text = reply.Summary;
                return reply;
            }
            catch (Exception ex)
            {
                CommandOutput.Text = ex.Message;
                return null;
            }
        }

        private void StartCheck_Click(object sender, RoutedEventArgs e)
        {
            var lines = new List<string>();
            string root = ServerPath.GetServersServerFiles(_serverId);
            string exe = Path.Combine(root, "NuclearOptionServer.exe");
            lines.Add(File.Exists(exe) ? "Server executable is in place." : "NuclearOptionServer.exe is missing. Install or update the server.");

            JObject config = null;
            try
            {
                config = NuclearOptionConfig.Load(_serverId);
            }
            catch (Exception ex)
            {
                lines.Add("DedicatedServerConfig.json could not be read. " + ex.Message);
            }

            if (config == null)
            {
                lines.Add("DedicatedServerConfig.json is missing. Open Settings and save, or start the server once, so the stock file is written.");
                CheckBox.Text = string.Join(Environment.NewLine, lines);
                return;
            }

            int game = ReadTokenPort(config, "Port");
            int query = ReadTokenPort(config, "QueryPort");
            bool gameOverride = TokenOverride(config, "Port");
            bool queryOverride = TokenOverride(config, "QueryPort");
            lines.Add(gameOverride ? "Game port override is on (" + game + ")." : "Game port override is off, so the server ignores the port and uses 7777.");
            lines.Add(queryOverride ? "Query port override is on (" + query + ")." : "Query port override is off, so the server ignores the query port and uses 7778.");
            if (game == query)
            {
                lines.Add("The game port and the query port are the same. The query port should be the game port plus 1.");
            }
            else if (query != game + 1)
            {
                lines.Add("The query port is not the game port plus 1. Players can still join, and the server browser uses the query port you set.");
            }

            int remote = game + 2;
            foreach (string other in CollidingServers(game, query, remote))
            {
                lines.Add(other);
            }

            JArray rotation = config["MissionRotation"] as JArray;
            if (rotation == null || rotation.Count == 0)
            {
                lines.Add("The mission list is empty. Add Escalation or another mission before starting.");
            }
            else
            {
                string missionFolder = NuclearOptionConfig.Read(config, "MissionDirectory");
                foreach (JToken token in rotation)
                {
                    JObject key = token["Key"] as JObject;
                    if (key == null)
                    {
                        lines.Add("A mission row has no group and name.");
                        continue;
                    }

                    string group = (string)key["Group"] ?? string.Empty;
                    string name = (string)key["Name"] ?? string.Empty;
                    if (group == "User")
                    {
                        string folder = Path.Combine(missionFolder, name, name + ".json");
                        lines.Add(File.Exists(folder)
                            ? "User mission " + name + " is in the mission folder."
                            : "User mission " + name + " was not found at " + folder + ".");
                    }

                    if (group == "Workshop" && !name.All(char.IsDigit))
                    {
                        lines.Add("Workshop mission \"" + name + "\" should be the published file id, digits only.");
                    }
                }
            }

            int slots;
            int.TryParse(NuclearOptionConfig.Read(config, "MaxPlayers"), NumberStyles.Integer, CultureInfo.InvariantCulture, out slots);
            if (slots > 16)
            {
                lines.Add("Player slots are " + slots + ". The in-game list warns that more than 16 can hurt performance.");
            }

            bool plugins = Directory.Exists(Path.Combine(root, "BepInEx", "plugins"))
                && Directory.EnumerateFiles(Path.Combine(root, "BepInEx", "plugins"), "*.dll", SearchOption.AllDirectories).Any();
            bool modded = string.Equals(NuclearOptionConfig.Read(config, "ModdedServer"), "true", StringComparison.OrdinalIgnoreCase);
            if (plugins && !modded)
            {
                lines.Add("BepInEx plugins are installed and Modded server is off. Turn it on if those plugins change gameplay.");
            }
            else if (plugins)
            {
                lines.Add("BepInEx plugins are installed and Modded server is on.");
            }
            else
            {
                lines.Add("No BepInEx gameplay plugins were found. Steam Workshop plane skins are installed by players, not by this server.");
            }

            if (NommClient.Installed(_serverId).Count > 0 && !File.Exists(Path.Combine(root, "winhttp.dll")))
            {
                lines.Add("NOMM mods are recorded, and the BepInEx loader (winhttp.dll) is missing. Install the mod again from the Mod Manager.");
            }

            string ban = NuclearOptionConfig.BanFile(_serverId);
            lines.Add(File.Exists(ban) ? "Ban file is in place." : "ban_list.txt will be created when you save the Bans tab.");
            CheckBox.Text = string.Join(Environment.NewLine, lines);
            StatusText.Text = "Start check finished.";
        }

        private static int ReadTokenPort(JObject config, string name)
        {
            JObject port = config[name] as JObject;
            int value;
            if (port != null && int.TryParse(port["Value"] == null ? null : port["Value"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }

            return name == "QueryPort" ? 7778 : 7777;
        }

        private static bool TokenOverride(JObject config, string name)
        {
            JObject port = config[name] as JObject;
            return port != null && port["IsOverride"] != null && port["IsOverride"].Type == JTokenType.Boolean && (bool)port["IsOverride"];
        }

        private List<string> CollidingServers(int game, int query, int remote)
        {
            var lines = new List<string>();
            string root = ServerPath.Get(ServerPath.FolderName.Servers);
            if (!Directory.Exists(root))
            {
                return lines;
            }

            foreach (string directory in Directory.GetDirectories(root))
            {
                string id = Path.GetFileName(directory);
                if (id == _serverId)
                {
                    continue;
                }

                ServerConfig other;
                try
                {
                    other = new ServerConfig(id);
                }
                catch
                {
                    continue;
                }

                if (other.ServerGame != NUCLEAROPTION.FullName)
                {
                    continue;
                }

                int otherGame;
                int otherQuery;
                int.TryParse(other.ServerPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out otherGame);
                int.TryParse(other.ServerQueryPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out otherQuery);
                int otherRemote = otherGame + 2;
                if (game == otherGame || game == otherQuery || game == otherRemote
                    || query == otherGame || query == otherQuery || query == otherRemote
                    || remote == otherGame || remote == otherQuery || remote == otherRemote)
                {
                    lines.Add("Ports overlap server " + id + " (" + other.ServerName + "), which uses game " + otherGame + ", query " + otherQuery + ", remote " + otherRemote + ".");
                }
            }

            return lines;
        }

        private void SyncMapFromFirstMission()
        {
            if (_missions.Count == 0)
            {
                JArray rotation = _config["MissionRotation"] as JArray;
                if (rotation == null || rotation.Count == 0)
                {
                    return;
                }

                JObject key = rotation[0]["Key"] as JObject;
                if (key != null && !string.IsNullOrWhiteSpace((string)key["Name"]))
                {
                    string name = (string)key["Name"];
                    ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMap, name);
                    RefreshServerRowMap(name);
                }

                return;
            }

            string first = (_missions[0].Name ?? string.Empty).Trim();
            if (first.Length > 0)
            {
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMap, first);
                RefreshServerRowMap(first);
            }
        }

        private void RefreshServerRow(string name, string port, string query, string slots)
        {
            MainWindow main = Owner as MainWindow;
            if (main == null)
            {
                return;
            }

            foreach (object item in main.ServerGrid.Items)
            {
                ServerTable row = item as ServerTable;
                if (row != null && row.ID == _serverId)
                {
                    row.Name = name;
                    row.Port = port;
                    row.QueryPort = query;
                    row.Maxplayers = slots;
                    main.ServerGrid.Items.Refresh();
                    break;
                }
            }
        }

        private void RefreshServerRowMap(string map)
        {
            MainWindow main = Owner as MainWindow;
            if (main == null)
            {
                return;
            }

            foreach (object item in main.ServerGrid.Items)
            {
                ServerTable row = item as ServerTable;
                if (row != null && row.ID == _serverId)
                {
                    row.Defaultmap = map;
                    main.ServerGrid.Items.Refresh();
                    break;
                }
            }
        }

        private string ValueOf(string path)
        {
            foreach (FieldEditor editor in _editors)
            {
                if (editor.Path == path)
                {
                    return editor.Value();
                }
            }

            return string.Empty;
        }

        private static int ReadPort(string text, int fallback)
        {
            int port;
            if (!int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
            {
                return fallback;
            }

            return port;
        }
    }

    sealed class FieldEditor
    {
        public string Path;
        public string Kind;
        public bool TrackStock;
        public string Search;
        public TextBlock Label;
        public TextBlock Help;
        public TextBox Text;
        public ComboBox Choice;
        public CheckBox Check;
        public StackPanel Panel;

        public string Value()
        {
            if (Check != null)
            {
                return Check.IsChecked == true ? "true" : "false";
            }

            if (Choice != null)
            {
                return Choice.SelectedValue == null ? "0" : Choice.SelectedValue.ToString();
            }

            return Text == null ? string.Empty : Text.Text.Trim();
        }
    }

    sealed class Choice
    {
        public Choice(string value, string label)
        {
            Value = value;
            Label = label;
        }

        public string Value { get; private set; }
        public string Label { get; private set; }
    }

    sealed class MissionRow
    {
        public string Group { get; set; }
        public string Name { get; set; }
        public string MaxSeconds { get; set; }
    }

    sealed class NoPlayerRow
    {
        public string SteamId { get; set; }
        public string Faction { get; set; }
    }
}
