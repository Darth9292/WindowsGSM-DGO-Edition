using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Discord;
using Discord.Rest;
using Discord.WebSocket;

namespace WindowsGSM.DiscordBot
{
	class Bot
	{
		private DiscordSocketClient _client;
		private ControlPanel _panel;
		private string _donorType;
		private SocketTextChannel _dashboardTextChannel;
		private RestUserMessage _dashboardMessage;
		private CancellationTokenSource _cancellationTokenSource;

		public Bot()
		{
			Configs.CreateConfigs();
		}

		public async Task<bool> Start()
		{
			_client = new DiscordSocketClient(new DiscordSocketConfig
			{
				GatewayIntents = GatewayIntents.AllUnprivileged | GatewayIntents.MessageContent
			});
			_client.Ready += On_Bot_Ready;
			_panel = new ControlPanel(_client);
			new Commands(_client, _panel);

			try
			{
				await _client.LoginAsync(TokenType.Bot, Configs.GetBotToken());
				await _client.StartAsync();
			}
			catch
			{
				return false;
			}

			return true;
		}

		private async Task On_Bot_Ready()
		{
			try
			{
				Stream stream = Application.GetResourceStream(new Uri($"pack://application:,,,/Images/WindowsGSM{(string.IsNullOrWhiteSpace(_donorType) ? string.Empty : $"-{_donorType}")}.png")).Stream;
				await _client.CurrentUser.ModifyAsync(x =>
				{
					x.Username = "WindowsGSM";
					x.Avatar = new Image(stream);
				});
			}
			catch
			{
				// ignore
			}

			List<Task> tasks = new List<Task>
			{
				StartDiscordPresenceUpdate(),
			};

			_cancellationTokenSource = new CancellationTokenSource();
			if (_panel != null)
			{
				_panel.StartDashboard(_cancellationTokenSource.Token);
			}

			await Task.Run(() =>
			{
				try
				{
					Task.WaitAny(tasks.ToArray(), _cancellationTokenSource.Token);
				}
				catch (AggregateException e)
				{
					System.Diagnostics.Debug.WriteLine($"{e.Message}");
				}
			});
		}

		private async Task StartDiscordPresenceUpdate()
		{
			while (_client != null && _client.CurrentUser != null)
			{
				if (Application.Current != null)
				{
					await Application.Current.Dispatcher.Invoke(async () =>
					{
						MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
						int serverCount = WindowsGSM.ServerGrid.Items.Count;
						await _client.SetGameAsync($"{serverCount} game server{(serverCount > 1 ? "s" : string.Empty)}");
					});
				}

				await Task.Delay(900000);
			}
		}


		public void SetDonorType(string donorType)
		{
			_donorType = donorType;
		}

		public async Task Stop()
		{
			if (_client != null)
			{
				try
				{
					_cancellationTokenSource?.Cancel();
				}
				catch (Exception e)
                {
                    System.Diagnostics.Debug.WriteLine($"{e.Message}");
                }

				await _client.StopAsync();

				// Delete the message after the bot stop
				try
				{
					if (_dashboardTextChannel != null)
					{
                        await _dashboardTextChannel.DeleteMessageAsync(_dashboardMessage);
                        _dashboardMessage = null;
                    }
				}
				catch
				{
					// ignore
				}
			}
		}

		public string GetInviteLink()
		{
			string clientId = (_client != null && _client.CurrentUser != null) ? _client.CurrentUser.Id.ToString() : string.Empty;
			if (string.IsNullOrWhiteSpace(clientId))
			{
				clientId = ClientIdFromToken(Configs.GetBotToken());
			}

			if (string.IsNullOrWhiteSpace(clientId))
			{
				return string.Empty;
			}

			return "https://discord.com/oauth2/authorize?client_id=" + clientId + "&permissions=67497024&scope=bot";
		}

		private static string ClientIdFromToken(string token)
		{
			if (string.IsNullOrWhiteSpace(token))
			{
				return string.Empty;
			}

			token = token.Trim();
			if (token.StartsWith("Bot ", StringComparison.OrdinalIgnoreCase))
			{
				token = token.Substring(4).Trim();
			}

			string[] parts = token.Split('.');
			if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0]))
			{
				return string.Empty;
			}

			string segment = parts[0].Replace('-', '+').Replace('_', '/');
			switch (segment.Length % 4)
			{
				case 2: segment += "=="; break;
				case 3: segment += "="; break;
			}

			try
			{
				string id = Encoding.UTF8.GetString(Convert.FromBase64String(segment)).Trim();
				ulong parsed;
				if (ulong.TryParse(id, out parsed) && parsed > 0)
				{
					return id;
				}
			}
			catch
			{
				// The saved value is not a Discord bot token.
			}

			return string.Empty;
		}
	}
}
