using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Sekai;
using Sekai.VLPlayer;

namespace ReSekai
{
	/// <summary>SekaiVL's part of the remote control: its name, the list page tools (list_lives, enter_live, exit_live) and status.</summary>
	public sealed partial class ReSekaiRemote
	{
		private const string AgentName = "SekaiVL 虚拟演唱会播放器";

		private const string McpInstructions = "SekaiVL 虚拟演唱会播放器。完整说明（坐标、关键帧行为、构图、例子）请调用 help 工具（同 GET /help）。先调用 status。列表页用 list_lives、enter_live 进入演出（会先下载），"
			+ "进入后用 screenshot 看画面、camera 摆机位、playback 控制播放、record 录制视频。时间单位是秒，从演出开头算；角色编号从 1 开始。";

		private static List<Tool> Tools()
		{
			if (tools != null) return tools;
			tools = new List<Tool>
			{
				new Tool { Name = "help", Run = (r, c) => r.Help(c), Schema = Schema("{}"),
					Description = "完整使用说明（同 GET /help）：调用方式、坐标和时间约定、关键帧的确切行为、工作流程、构图建议、限制。第一次使用先读。" },
				new Tool { Name = "status", Run = (r, c) => r.Status(c), Schema = Schema("{}"),
					Description = "当前状态：在列表页还是演出里、播放时间、章节（每首歌和 MC 的起止秒数）、机位、角色名单（cast）、录制进度。" },
				new Tool { Name = "list_lives", Run = (r, c) => r.ListLives(c),
					Schema = Schema("{\"query\":{\"type\":\"string\",\"description\":\"名称或编号的一部分\"},\"limit\":{\"type\":\"integer\",\"default\":30}}"),
					Description = "在列表页查找演出，返回编号、名称和节目单（JSON）。" },
				new Tool { Name = "enter_live", Run = (r, c) => r.EnterLive(c),
					Schema = Schema("{\"id\":{\"type\":\"integer\"},\"audience\":{\"type\":\"boolean\",\"default\":true,\"description\":\"加载观众席\"}}", "id"),
					Description = "从列表页进入演出（缺资源会先下载）。立刻返回，用 status 看进度，screen 变成 live 且 phase 为 Ready 即可操作。" },
				new Tool { Name = "exit_live", Run = (r, c) => r.ExitLive(c), Schema = Schema("{}"), Description = "退出演出，回到列表页。" }
			};
			tools.AddRange(PlayerTools());
			return tools;
		}

		/// <summary>The gamepad's part of status: the focus ring (null when it is not showing) and the mapping.</summary>
		private static void PadStatus(JObject o)
		{
			o["nav"] = ReSekai.ReSekaiGui.NavFocusInfo;
			o["nav_controls"] = ReSekai.ReSekaiGui.NavDump;
			o["gamepad_map"] = ReSekaiGamepad.MapText;
			o["volume"] = Math.Round(ReSekaiAudio.Volume, 3);
		}

		private IEnumerator Status(Call c)
		{
			var o = new JObject { ["update"] = ReSekaiUpdate.ToJson() };
			IReSekaiPlayer p = Player();
			if (p == null)
			{
				VLBootDashboard d = FindObjectOfType<VLBootDashboard>();
				o["screen"] = d != null ? "list" : "loading";
				if (d != null)
				{
					o["busy"] = d.IsBusy;
					o["message"] = d.StatusLine;
					if (d.IsBusy) o["progress"] = Math.Round(d.Progress, 2);
				}
				PadStatus(o);
				c.Json(o);
				yield break;
			}
			o["screen"] = "live";
			o["live"] = new JObject { ["id"] = p.ContentId, ["name"] = p.ContentTitle };
			PlayerStatus(o, p);
			PadStatus(o);
			c.Json(o);
		}

		private IEnumerator ListLives(Call c)
		{
			string query = (string)c.Args["query"] ?? string.Empty;
			int limit = Mathf.Clamp((int?)c.Args["limit"] ?? 30, 1, 200);
			if (!VLBootDashboard.IsMasterLoaded) throw new InvalidOperationException("演出列表还没加载（在列表页等一下或先同步）");
			var found = VLBootDashboard.FindLives(query).ToList();
			var lives = new JArray();
			foreach (var vl in found.Take(limit))
			{
				lives.Add(new JObject
				{
					["id"] = vl.id, ["name"] = vl.name,
					["setlist"] = new JArray(VLBootDashboard.DescribeSetlist(vl).Select(line => line.Replace(".  ", ". ")).Cast<object>().ToArray())
				});
			}
			c.Json(new JObject { ["total"] = found.Count, ["shown"] = lives.Count, ["lives"] = lives });
			yield break;
		}

		private IEnumerator EnterLive(Call c)
		{
			if (Player() != null) throw new InvalidOperationException("已经在演出里，先 exit_live");
			VLBootDashboard d = FindObjectOfType<VLBootDashboard>();
			if (d == null) throw new InvalidOperationException("列表页还没准备好");
			string error = d.RemoteEnter((int)c.Args["id"], (bool?)c.Args["audience"] ?? true);
			if (error != null) throw new InvalidOperationException(error);
			c.Text("已开始（下载后进入），用 status 查看进度。");
			yield break;
		}

		private IEnumerator ExitLive(Call c)
		{
			IReSekaiPlayer p = Player();
			if (p == null) throw new InvalidOperationException("不在演出里");
			if (p.IsRecorderBusy) throw new InvalidOperationException("正在录制，先 record action=cancel");
			p.ReturnToDashboard();
			c.Text("正在回到列表页。");
			yield break;
		}
	}
}
