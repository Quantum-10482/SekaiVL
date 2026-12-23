using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ReSekai;
using G = ReSekai.ReSekaiGui;

namespace Sekai.VLPlayer
{
	/// <summary>Start screen (VLBoot.unity): sync, pick a virtual live, download it and enter Core.unity.</summary>
	public class VLBootDashboard : MonoBehaviour
	{
		private const float RowHeight = 58f;
		private const string PrefAudience = "INCLUDE_AUDIENCE";
		private const string PrefSelected = "SELECTED_LIVE";
		private static readonly string[] EnterSteps = { "下载资源", "转换贴图", "进入演出" };
		private static readonly string[] DownloadSteps = { "下载资源", "转换贴图" };

		/// <summary>The kinds of virtual live, in the order of the filter.</summary>
		private static readonly string[] TypeOrder = { "normal", "cheerful_carnival", "solo_virtual_live", "virtual_message", "beginner", "archive", "paid" };
		private static readonly string[] TypeNames = { "普通", "嘉年华", "单人", "留言", "新手", "回放", "付费" };

		private enum PartKind
		{
			Talk,
			Song,
			Message,
			Other
		}

		private struct Part
		{
			public PartKind Kind;
			public string Text;
		}

		// Survive the trip into a live and back; the order, the kind and the search are kept between runs too.
		private const string PrefOldestFirst = "LIST_OLDEST_FIRST";
		private const string PrefType = "LIST_TYPE";
		private const string PrefSearch = "LIST_SEARCH";
		private static string searchFilter = PlayerPrefs.GetString(PrefSearch, string.Empty);
		/// <summary>By start time; earliest first unless switched (the list's order before there was a switch).</summary>
		private static bool oldestFirst = PlayerPrefs.GetInt(PrefOldestFirst, 1) == 1;
		/// <summary>The kind shown (null: all).</summary>
		private static string typeFilter = NullIfEmpty(PlayerPrefs.GetString(PrefType, string.Empty));
		private static Vector2 listScroll;

		/// <summary>Bring the selected live's row into view at the next drawing (on opening, after the list changed).</summary>
		private bool locateSelected = true;

		// 继续观看: where the selected live was left, read when the selection changes.
		private int resumeOf = int.MinValue;
		private bool hasResume;
		private VLResume.Spot resume;

		private readonly List<MasterVirtualLive> lives = new List<MasterVirtualLive>();
		private readonly List<KeyValuePair<string, int>> typeCounts = new List<KeyValuePair<string, int>>();
		private readonly List<Part> parts = new List<Part>();
		private int partsOf;

		// The size of the faint number behind the header, worked out once per live and width.
		private int numberOf = int.MinValue, numberSize;
		private float numberAt;
		private int foundCount;
		private ReSekaiLauncher launcher;
		private MasterVirtualLive selected;
		private Vector2 detailScroll;
		private bool includeAudience;

		private static MasterDataManager Master => CP.SingletonMonoBehaviour<MasterDataManager>.Instance;

		internal bool IsBusy => launcher.Busy;
		internal string StatusLine => launcher.Status;
		internal float Progress => launcher.Progress;
		internal static bool IsMasterLoaded => Master != null && Master.IsLoaded;

		/// <summary>Lives that can be played, filtered by part of the name or number.</summary>
		internal static IEnumerable<MasterVirtualLive> FindLives(string query)
		{
			if (!IsMasterLoaded) return Enumerable.Empty<MasterVirtualLive>();
			string q = (query ?? string.Empty).Trim();
			return Master.GetAllMasterVirtualLives().Where(vl => vl != null
				&& !string.Equals(vl.virtualLiveType, "streaming", StringComparison.OrdinalIgnoreCase)
				&& vl.virtualLiveSetlists != null && vl.virtualLiveSetlists.Length > 0
				&& (q.Length == 0 || (vl.name != null && vl.name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) || vl.id.ToString().Contains(q)));
		}

		/// <summary>Remote control: download and enter like the button does. Returns why it cannot, or null.</summary>
		internal string RemoteEnter(int id, bool audience)
		{
			if (launcher.Busy) return "正在忙：" + launcher.Status;
			MasterVirtualLive vl = FindLives(id.ToString()).FirstOrDefault(x => x.id == id);
			if (vl == null) return $"没有可播放的演出 {id}";
			selected = vl;
			includeAudience = audience;
			PrepareAndEnterAsync(vl, true).Forget();
			return null;
		}

		private void Awake()
		{
			launcher = new ReSekaiLauncher(new ReSekaiLauncher.Host
			{
				Page = "演出",
				MasterUrl = () => EnvironmentConfig.MasterDataBaseUrl,
				SetMasterUrl = url => EnvironmentConfig.MasterDataBaseUrl = url,
				SourceNames = EnvironmentConfig.MasterDataSourceNames,
				SourceUrls = EnvironmentConfig.MasterDataSourceUrls,
				Sync = force => SyncAsync(force).Forget(),
				CacheCleaned = () =>
				{
					CP.SingletonMonoBehaviour<AssetBundleManager>.Instance.ClearCache();
					VLCdnClient.LoadCachedAsync().Forget();
				},
				RemoteCan = "进入演出、截图、摆机位、编辑关键帧、录制",
				// The player's settings (画质, 帧率, HDR, 声音, 手柄按键 …) under 显示: the same drawing code as the player's
				// 设置 drawer, so a setting has one place and one look whether a live runs or not.
				LeftCards = s => ReSekai.ReSekaiPlayerSettings.DrawSettingsPageCards(s)
			});
		}

		private void Start()
		{
			Screen.sleepTimeout = SleepTimeout.NeverSleep;
			includeAudience = PlayerPrefs.GetInt(PrefAudience, 1) != 0;
			StartupAsync().Forget();
		}

		private void OnDestroy()
		{
			launcher.Dispose();
			// The search is written to disk here (not at every key) and with each selection.
			PlayerPrefs.Save();
			// The focus ring's state is static (ReSekaiGui): left showing, the list's ring could be drawn at its old place
			// over the live's loading panel and the player (DrawTooltip draws the last registered controls while nobody
			// feeds) until Menu took the pad. The list goes with VLBoot.unity when a live starts; back on the list the
			// first push shows the ring again.
			G.NavClear();
		}

		private void Update()
		{
			// The settings page's 手柄按键 waits for a pad control only while its rows are drawn: ticked here too, so leaving
			// the page by mouse or touch cancels the wait instead of leaving the pad silenced (ReSekaiGamepad.Capturing).
			ReSekaiPlayerSettings.Tick();
			// A gamepad moves the focus ring through the list and the panels (south presses); east goes back like Escape.
			bool pad = ReSekaiGamepad.Connected;
			if (pad)
			{
				ReSekaiGamepad.InterfaceMode = true;
				ReSekaiPadNav.Feed();
			}
			// Esc, the mouse's back button (and a test's Back) through ReSekaiInput, as SekaiMV's list; the pad's east as the
			// player maps it (nothing while the settings page waits for a pad control: ReSekaiGamepad.Capturing).
			bool back = ReSekaiInput.PressedOnKeyboard(ReSekaiAction.Back) || (pad && ReSekaiGamepad.RawPressed(ReSekaiGamepad.Control.East));
			if (!back) return;
			// A text field with the keyboard (the search) takes the press: it only leaves the field.
			if (ReSekaiInput.Typing)
			{
				ReSekaiInput.LeaveField();
				return;
			}
			// The settings page's 手柄按键 waiting for a control: Esc cancels that, and goes no further back.
			if (ReSekaiPlayerSettings.TakeBack()) return;
			launcher.Back();
		}

		private async UniTaskVoid StartupAsync()
		{
			if (Master.IsLoaded && VLCdnClient.IsOfflineReady)
			{
				// Back from a live: everything is still loaded.
				RebuildList();
				launcher.Net = VLCdnClient.IsCdnReady ? ReSekaiLauncher.NetState.Online : ReSekaiLauncher.NetState.Offline;
				EnterAgainAfterFailure();
				return;
			}
			// As SekaiMV and SekaiCP: sync at every start; offline, the data of the last sync.
			await launcher.Run("正在同步", true, async ct =>
			{
				bool online = await VLCdnClient.SyncAllAsync(false, SetStatus, ct);
				if (online)
				{
					launcher.Net = ReSekaiLauncher.NetState.Online;
				}
				else
				{
					ct.ThrowIfCancellationRequested();
					string why = launcher.Status;
					bool cached = await VLCdnClient.LoadCachedAsync(SetStatus);
					launcher.Net = cached ? ReSekaiLauncher.NetState.Offline : ReSekaiLauncher.NetState.Failed;
					launcher.Status = cached ? "离线：只能播放已下载的演出。" + why : why + "（第一次使用需要联网）";
				}
				RebuildList();
			});
			EnterAgainAfterFailure();
		}

		/// <summary>重试 on the player's failure panel came back here: download, prepare and enter the same live again.</summary>
		private void EnterAgainAfterFailure()
		{
			if (!VLResume.TakeRetry(out int id, out bool audience, out long at)) return;
			if (launcher.Busy) return;
			MasterVirtualLive vl = FindLives(id.ToString()).FirstOrDefault(x => x.id == id);
			if (vl == null)
			{
				launcher.Say($"无法重试：没有可播放的演出 {id}", ReSekaiToastKind.Error);
				return;
			}
			Select(vl);
			locateSelected = true;
			includeAudience = audience;
			PrepareAndEnterAsync(vl, true, at).Forget();
		}

		private void SetStatus(string text)
		{
			launcher.Status = text;
		}

		private void RebuildList()
		{
			List<MasterVirtualLive> found = FindLives(searchFilter).ToList();
			found.Sort((a, b) => a.startAt != b.startAt ? a.startAt.CompareTo(b.startAt) : a.id.CompareTo(b.id));
			if (!oldestFirst) found.Reverse();
			foundCount = found.Count;
			typeCounts.Clear();
			foreach (IGrouping<string, MasterVirtualLive> group in found.GroupBy(vl => vl.virtualLiveType ?? string.Empty))
			{
				typeCounts.Add(new KeyValuePair<string, int>(group.Key, group.Count()));
			}
			typeCounts.Sort((a, b) => TypeRank(a.Key).CompareTo(TypeRank(b.Key)));
			if (typeFilter != null && typeCounts.All(t => t.Key != typeFilter)) typeFilter = null;

			lives.Clear();
			lives.AddRange(typeFilter == null ? found : found.Where(vl => (vl.virtualLiveType ?? string.Empty) == typeFilter));
			int wanted = selected != null ? selected.id : PlayerPrefs.GetInt(PrefSelected, 0);
			selected = lives.FirstOrDefault(vl => vl.id == wanted) ?? selected ?? lives.FirstOrDefault();
			locateSelected = true;
		}

		private static string NullIfEmpty(string text) => string.IsNullOrEmpty(text) ? null : text;

		/// <summary>The kind chips and the search, as the user left them (not the kind RebuildList drops while a search hides it).</summary>
		private static void SaveListPicks(bool type, bool search)
		{
			if (type) PlayerPrefs.SetString(PrefType, typeFilter ?? string.Empty);
			if (search) PlayerPrefs.SetString(PrefSearch, searchFilter ?? string.Empty);
		}

		private static int TypeRank(string type)
		{
			int i = Array.IndexOf(TypeOrder, type);
			return i >= 0 ? i : TypeOrder.Length;
		}

		private static string TypeName(string type)
		{
			int i = Array.IndexOf(TypeOrder, type);
			return i >= 0 ? TypeNames[i] : string.IsNullOrEmpty(type) ? "其他" : type;
		}

		private async UniTaskVoid SyncAsync(bool forceCookie)
		{
			await launcher.Run("正在同步", true, async ct =>
			{
				bool online = await VLCdnClient.SyncAllAsync(forceCookie, SetStatus, ct);
				launcher.Net = online ? ReSekaiLauncher.NetState.Online : ReSekaiLauncher.NetState.Failed;
				if (online) RebuildList();
			});
		}

		/// <summary><paramref name="resumeAt"/>: the position to continue from (继续观看), -1 from the top.</summary>
		private async UniTaskVoid PrepareAndEnterAsync(MasterVirtualLive vl, bool enterAfterDownload, long resumeAt = -1L)
		{
			if (vl == null) return;
			string title = (enterAfterDownload ? "正在准备" : "正在下载") + $"「{vl.name}」";
			await launcher.Run(title, false, async ct =>
			{
				if (!VLCdnClient.IsCdnReady && !VLCdnClient.IsOfflineReady) await SyncOrThrow(ct);

				var bootData = new VirtualLiveBootData { IncludeAudienceAvatars = includeAudience };
				if (!bootData.PrepareSetlists(vl.id)) throw new Exception($"演出 {vl.id} 的节目单读取失败");

				// The first bundles say which characters, stages and songs the rest consists of.
				await EnsureDownloaded(bootData.GetPreDownloadAssetBundleNameList(), "1/2 ", 0f, 0.2f, ct);
				launcher.Status = "解析演出内容…";
				await UniTask.Yield();
				bootData.FinalizeAfterPreDownload();
				List<string> bundles = bootData.GetDownloadAssetBundleNameList();
				await EnsureDownloaded(bundles, "2/2 ", 0.2f, 0.9f, ct);

				launcher.Step = 1;
				await ReSekaiBundlePatcher.PrepareAsync(VLCdnClient.GetStoragePaths(bundles), (done, total) =>
				{
					launcher.Status = $"转换贴图 {done}/{total}（每个文件只做一次）";
					launcher.Progress = 0.9f + 0.1f * done / Mathf.Max(1, total);
				}, ct);

				launcher.Status = $"「{vl.name}」已就绪";
				if (!enterAfterDownload) return;
				launcher.Step = 2;
				launcher.Progress = 1f;
				VirtualLiveBootData.ActiveBootData = bootData;
				// Set just before the scene changes, so a cancelled download leaves nothing behind.
				VLResume.SetStart(vl.id, resumeAt);
				PlayerPrefs.Save();
				Sekai.Core.EntryPoint.PlayMode = Sekai.Core.PlayMode.SuperVirtualLive;
				CP.SingletonMonoBehaviour<SceneManager>.Instance.RequestScene(SceneManager.Scene.Core);
			}, enterAfterDownload ? EnterSteps : DownloadSteps);
		}

		private async UniTask SyncOrThrow(CancellationToken ct)
		{
			bool ok = await VLCdnClient.SyncAllAsync(false, SetStatus, ct);
			ct.ThrowIfCancellationRequested();
			if (!ok) throw new Exception(launcher.Status);
			launcher.Net = ReSekaiLauncher.NetState.Online;
		}

		private async UniTask EnsureDownloaded(List<string> bundles, string prefix, float from, float to, CancellationToken ct)
		{
			List<string> missing = VLCdnClient.GetMissingBundles(bundles);
			if (missing.Count > 0 && !VLCdnClient.IsCdnReady)
			{
				// Everything cached plays offline; only a download needs the network.
				await SyncOrThrow(ct);
				missing = VLCdnClient.GetMissingBundles(bundles);
			}
			await VLCdnClient.DownloadBundlesAsync(missing, (text, p) =>
			{
				launcher.Status = prefix + text;
				launcher.Progress = Mathf.Lerp(from, to, p);
			}, ct);
			launcher.Progress = to;
		}

		// ------------------------------------------------------------------ setlist

		private static IEnumerable<Part> Setlist(MasterVirtualLive vl)
		{
			foreach (MasterVirtualLiveSetlist part in vl.virtualLiveSetlists.OrderBy(x => x.seq))
			{
				string type = part.virtualLiveSetlistType;
				// MC entries can name a song too.
				if (type != null && type.StartsWith("mc", StringComparison.OrdinalIgnoreCase))
				{
					yield return new Part { Kind = PartKind.Talk, Text = "MC" };
				}
				else if (part.musicId.HasValue)
				{
					var music = Master.GetMasterMusicAll(part.musicId.Value);
					yield return new Part { Kind = PartKind.Song, Text = music?.music != null ? music.music.title : $"歌曲 {part.musicId.Value}" };
				}
				else if (type == "virtual_message")
				{
					yield return new Part { Kind = PartKind.Message, Text = "语音留言" };
				}
				else
				{
					yield return new Part { Kind = PartKind.Other, Text = type };
				}
			}
		}

		/// <summary>The setlist as numbered lines (the remote control's list of lives).</summary>
		internal static IEnumerable<string> DescribeSetlist(MasterVirtualLive vl)
		{
			int index = 1;
			foreach (Part part in Setlist(vl))
			{
				yield return $"{index++}.  {(part.Kind == PartKind.Song ? "♪ " : string.Empty)}{part.Text}";
			}
		}

		private void Select(MasterVirtualLive vl)
		{
			selected = vl;
			detailScroll = Vector2.zero;
			PlayerPrefs.SetInt(PrefSelected, vl.id);
			PlayerPrefs.Save();
		}

		/// <summary>Where the selected live was left, if it can be continued (read once per selection).</summary>
		private bool ResumeOfSelected(out VLResume.Spot spot)
		{
			if (selected == null)
			{
				spot = default;
				return false;
			}
			if (resumeOf != selected.id)
			{
				resumeOf = selected.id;
				hasResume = VLResume.TryGet(selected.id, out resume);
			}
			spot = resume;
			return hasResume;
		}

		// ------------------------------------------------------------------ drawing

		private void OnGUI()
		{
			Rect body = launcher.Begin();
			if (launcher.Page != 0)
			{
				launcher.DrawPage(body);
			}
			else if (body.width < 720f)
			{
				// Portrait: list on top, details below.
				float h = Mathf.Round(body.height * 0.46f);
				DrawList(new Rect(body.x, body.y, body.width, h - 5f));
				DrawDetail(new Rect(body.x, body.y + h + 5f, body.width, body.height - h - 5f));
			}
			else
			{
				float gap = launcher.Compact ? 10f : 20f;
				float w = Mathf.Round(Mathf.Clamp(body.width * 0.405f, 300f, 620f));
				DrawList(new Rect(body.x, body.y, w, body.height));
				DrawDetail(new Rect(body.x + w + gap, body.y, body.width - w - gap, body.height));
			}
			launcher.End();
		}

		private void DrawList(Rect rect)
		{
			G.Panel(rect);
			bool compact = launcher.Compact;
			float pad = compact ? 12f : 20f;
			var col = new G.Column(rect.x + pad, rect.y + pad, rect.width - pad * 2f);

			if (!compact)
			{
				Rect head = col.Take(28f, 12f);
				G.Text(head, "演出", 18, G.TextColor, true);
				const string unit = " 场可播放";
				float unitWidth = G.Measure(unit, 12);
				G.Text(new Rect(head.xMax - unitWidth, head.y + 2f, unitWidth, head.height), unit, 12, G.TextDim);
				G.Text(new Rect(head.x, head.y + 2f, head.width - unitWidth, head.height), lives.Count.ToString(), 12, G.TextDim, false, TextAnchor.MiddleRight, false, ReSekaiFont.Mono);
			}

			Rect searchRow = col.Take(compact ? 38f : 44f, 12f);
			string order = oldestFirst ? "最早在前" : "最新在前";
			float orderWidth = G.Measure(order, 13) + 46f;
			string filter = G.TextField(new Rect(searchRow.x, searchRow.y, searchRow.width - orderWidth - 8f, searchRow.height), "vl-search", searchFilter, 60, "搜索名称或编号", ReSekaiIcon.Search);
			if (G.Button(new Rect(searchRow.xMax - orderWidth, searchRow.y, orderWidth, searchRow.height), order, oldestFirst ? ReSekaiIcon.ChevronUp : ReSekaiIcon.ChevronDown,
				G.Look.Line, tip: "按开始时间切换顺序", fontSize: 13))
			{
				oldestFirst = !oldestFirst;
				PlayerPrefs.SetInt(PrefOldestFirst, oldestFirst ? 1 : 0);
				PlayerPrefs.Save();
				RebuildList();
			}
			if (filter != searchFilter)
			{
				searchFilter = filter;
				// Written to disk with the next selection or on leaving the page, not at every key.
				SaveListPicks(false, true);
				RebuildList();
			}
			// On a phone the chips are the top of the list and scroll away with it, or they would leave it a few rows.
			if (!compact) col.Y += TypeChips(col.X, col.Y, col.W, false, true);

			Rect view = new Rect(col.X, col.Y, rect.xMax - col.X - 6f, rect.yMax - col.Y - (compact ? 8f : 14f));
			if (lives.Count == 0)
			{
				// The search and the kind are kept between runs, so say which one hides everything.
				string none = searchFilter.Trim().Length > 0 ? $"没有符合「{searchFilter.Trim()}」的演出，请修改或清空搜索" : "没有符合的演出";
				G.Paragraph(view, IsMasterLoaded ? none : launcher.Busy ? "正在同步…" : "还没有演出数据", 13, G.TextFaint, false, TextAnchor.MiddleCenter);
				return;
			}
			// Measured and drawn at one width (the narrowest the rows get, beside a scroll bar) so they wrap the same.
			float chipWidth = Mathf.Min(view.width - 12f, col.W);
			float top = compact ? TypeChips(0f, 0f, chipWidth, true, false) : 0f;
			if (locateSelected) LocateSelected(top, view.height);
			float width = Mathf.Min(G.BeginScroll(10, view, ref listScroll, top + lives.Count * RowHeight), col.W);
			if (compact) TypeChips(0f, 0f, chipWidth, true, true);
			// Only what is visible: the list has several hundred rows.
			int first = Mathf.Max(0, Mathf.FloorToInt((listScroll.y - top) / RowHeight));
			int last = Mathf.Min(lives.Count - 1, Mathf.CeilToInt((listScroll.y - top + view.height) / RowHeight));
			for (int i = first; i <= last; i++)
			{
				MasterVirtualLive vl = lives[i];
				bool on = selected != null && selected.id == vl.id;
				Rect row = new Rect(0f, top + i * RowHeight, width, RowHeight - 4f);
				bool picked = G.ListRow(row, on, vl.id);
				if (on) G.NavPrefer();   // a gamepad's ring first shows on the selected live
				if (picked) Select(vl);
				if (Event.current.type != EventType.Repaint) continue;
				G.Text(new Rect(row.x + 6f, row.y, 46f, row.height), vl.id.ToString(), 13, on ? G.AccentInk : G.TextFaint, false, TextAnchor.MiddleRight, false, ReSekaiFont.Mono);
				G.Line(new Rect(row.x + 68f, row.y + 7f, row.width - 80f, 22f), vl.name, 14, G.TextColor, on);
				string date = DateTimeOffset.FromUnixTimeMilliseconds(vl.startAt).LocalDateTime.ToString("yyyy-MM-dd");
				G.Text(new Rect(row.x + 68f, row.y + 29f, row.width - 80f, 18f), $"{date} · {vl.virtualLiveSetlists.Length} 段", 12, G.TextFaint, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
			}
			G.EndScroll();
		}

		/// <summary>
		/// On opening and after the order, the kind or the search changed: the selected live's row is brought to the middle
		/// of the list when it is not fully in view (a row already in view stays where it is); a live no longer listed
		/// shows the top of the list. <paramref name="top"/> is the height of the chips above the rows (on a phone).
		/// </summary>
		private void LocateSelected(float top, float viewHeight)
		{
			locateSelected = false;
			int at = selected != null ? lives.FindIndex(vl => vl.id == selected.id) : -1;
			if (at < 0)
			{
				listScroll = Vector2.zero;
				return;
			}
			float rowTop = top + at * RowHeight;
			if (rowTop >= listScroll.y && rowTop + RowHeight <= listScroll.y + viewHeight) return;
			float content = top + lives.Count * RowHeight;
			listScroll.y = Mathf.Clamp(rowTop + RowHeight / 2f - viewHeight / 2f, 0f, Mathf.Max(0f, content - viewHeight));
		}

		/// <summary>
		/// 全部 and one chip per kind found, with counts; they wrap onto more lines when the panel is narrow. Returns the
		/// height they take with the gap under them; <paramref name="draw"/> false only measures.
		/// </summary>
		private float TypeChips(float left, float top, float w, bool compact, bool draw)
		{
			if (typeCounts.Count < 2) return 0f;
			float height = compact ? 30f : 34f;
			float x = left, y = top, right = left + w;
			string picked = typeFilter;
			bool changed = false;
			for (int i = -1; i < typeCounts.Count; i++)
			{
				string name = i < 0 ? "全部" : TypeName(typeCounts[i].Key);
				string count = (i < 0 ? foundCount : typeCounts[i].Value).ToString();
				float cw = G.ChipWidth(name, count);
				if (x + cw > right + 0.5f && x > left)
				{
					x = left;
					y += height + 8f;
				}
				string key = i < 0 ? null : typeCounts[i].Key;
				if (draw && G.Chip(new Rect(x, y, cw, height), name, count, typeFilter == key) && typeFilter != key)
				{
					picked = key;
					changed = true;
				}
				x += cw + 6f;
			}
			float used = y + height + (compact ? 8f : 14f) - top;
			if (!changed) return used;
			typeFilter = picked;
			SaveListPicks(true, false);
			PlayerPrefs.Save();
			RebuildList();
			return used;
		}

		private void DrawDetail(Rect rect)
		{
			G.Panel(rect);
			if (selected == null)
			{
				G.Text(rect, IsMasterLoaded ? "左边没有选中的演出" : "同步完成后在这里显示演出内容", 14, G.TextFaint, false, TextAnchor.MiddleCenter);
				if (launcher.Busy) launcher.DrawBusy(new Rect(rect.x + 24f, rect.yMax - 108f, rect.width - 48f, 84f));
				return;
			}
			if (partsOf != selected.id)
			{
				partsOf = selected.id;
				parts.Clear();
				parts.AddRange(Setlist(selected));
			}
			bool compact = launcher.Compact || rect.height < 500f;
			float pad = compact ? 14f : 32f;
			bool repaint = Event.current.type == EventType.Repaint;

			// Header of the live: number, date, name.
			float heroHeight = compact ? 84f : 198f;
			Rect hero = new Rect(rect.x, rect.y, rect.width, heroHeight);
			G.HeaderBand(hero, 20f);
			string number = selected.id.ToString();
			string date = DateTimeOffset.FromUnixTimeMilliseconds(selected.startAt).LocalDateTime.ToString("yyyy-MM-dd");
			int songs = parts.Count(p => p.Kind == PartKind.Song), talks = parts.Count(p => p.Kind == PartKind.Talk);
			string summary = $"{parts.Count} 段节目 · {songs} 首歌 · {talks} 段 MC";
			using (G.Slate())
			{
				if (compact)
				{
					float tagWidth = G.TagWidth("No. " + number, 12, ReSekaiFont.Mono);
					G.Tag(new Rect(hero.x + pad, hero.y + 14f, tagWidth, 22f), "No. " + number, Color.white, G.Colors.Button, 12, ReSekaiFont.Mono);
					G.Text(new Rect(hero.x + pad + tagWidth + 10f, hero.y + 14f, 200f, 22f), date + "  " + summary, 12, G.TextDim);
					G.Line(new Rect(hero.x + pad, hero.y + 42f, hero.width - pad * 2f, 30f), selected.name, 19, G.TextColor, true);
				}
				else
				{
					float titleWidth = Mathf.Max(260f, hero.width * 0.64f - pad);
					if (repaint)
					{
						if (numberOf != selected.id || numberAt != hero.width)
						{
							numberOf = selected.id;
							numberAt = hero.width;
							// Beside the title when there is room, behind its end when there is not: 30 % to 50 % of the width,
							// however many digits the number has.
							float free = hero.width - 42f - pad - G.ParagraphWidth(selected.name, 28, titleWidth, true);
							float share = Mathf.Clamp(free, hero.width * 0.3f, hero.width * 0.5f);
							numberSize = Mathf.Clamp(Mathf.RoundToInt(share / (number.Length * 0.6f)), 72, 168);
						}
						G.Text(new Rect(hero.x, hero.y - 6f, hero.width - 22f, hero.height + 6f), number, numberSize, new Color(1f, 1f, 1f, 0.1f), false, TextAnchor.MiddleRight, true, ReSekaiFont.Display);
					}
					float tagWidth = G.TagWidth("No. " + number, 12, ReSekaiFont.Mono);
					G.Tag(new Rect(hero.x + pad, hero.y + 30f, tagWidth, 24f), "No. " + number, Color.white, G.Colors.Button, 12, ReSekaiFont.Mono);
					G.Text(new Rect(hero.x + pad + tagWidth + 12f, hero.y + 30f, 240f, 24f), date + " 开演", 12, G.TextDim, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
					float titleHeight = Mathf.Min(G.ParagraphHeight(selected.name, 28, titleWidth, true), 80f);
					// On one line the name is in the game's face like the other apps' titles; a name that wraps stays Source Han Sans.
					if (G.Measure(selected.name, 28, true, ReSekaiFont.Game) <= titleWidth) G.Text(new Rect(hero.x + pad, hero.y + 66f, titleWidth, titleHeight), selected.name, 28, G.TextColor, true, TextAnchor.MiddleLeft, false, ReSekaiFont.Game);
					else G.Paragraph(new Rect(hero.x + pad, hero.y + 66f, titleWidth, titleHeight), selected.name, 28, G.TextColor, true);
					G.Text(new Rect(hero.x + pad, hero.y + 72f + titleHeight, hero.width - pad * 2f, 22f), summary, 13, G.TextDim);
				}
			}

			// Actions at the bottom.
			float barHeight = compact ? 68f : 112f;
			Rect bar = new Rect(rect.x + pad, rect.yMax - barHeight, rect.width - pad * 2f, barHeight);
			// The bar is a shade off the panel (G.FootColor), under a hairline that runs the panel's width.
			G.RoundCorners(new Rect(rect.x, bar.y, rect.width, rect.yMax - bar.y), new Vector4(0f, 0f, 20f, 20f), G.FootColor);
			G.Fill(new Rect(rect.x, bar.y, rect.width, 1.5f), G.Hairline);
			Rect actions = compact ? new Rect(bar.x, bar.y + 10f, bar.width, 48f) : new Rect(bar.x, bar.y + 14f, bar.width, 84f);
			if (!launcher.DrawBusy(actions)) DrawActions(actions, compact);

			// The setlist between the two.
			float top = hero.yMax + (compact ? 10f : 24f);
			if (!compact)
			{
				float headingWidth = G.Measure("节目单", 15, true);
				G.Text(new Rect(rect.x + pad, top, headingWidth + 4f, 24f), "节目单", 15, G.TextColor, true);
				G.Line(new Rect(rect.x + pad + headingWidth + 12f, top + 1f, rect.width - pad * 2f - headingWidth - 12f, 24f), "按演出顺序，进入后可以按章节跳转", 12, G.TextDim);
				top += 36f;
			}
			const float pitch = 52f;
			Rect view = new Rect(rect.x + pad, top, rect.xMax - rect.x - pad - 8f, bar.y - top - (compact ? 8f : 16f));
			float width = Mathf.Min(G.BeginScroll(11, view, ref detailScroll, parts.Count * pitch - 6f), rect.width - pad * 2f);
			for (int i = 0; i < parts.Count; i++)
			{
				if (!repaint) break;
				Part part = parts[i];
				bool song = part.Kind == PartKind.Song;
				Rect row = new Rect(0f, i * pitch, width, pitch - 6f);
				G.Round(row, 12f, G.Raised);
				G.Text(new Rect(row.x + 16f, row.y, 30f, row.height), (i + 1).ToString("00"), 12, G.TextFaint, false, TextAnchor.MiddleLeft, false, ReSekaiFont.Mono);
				Rect tile = new Rect(row.x + 54f, row.center.y - 15f, 30f, 30f);
				G.Round(tile, 8f, song ? G.Accent(0.18f) : G.SelectedColor);
				ReSekaiIcons.Draw(tile, song ? ReSekaiIcon.Music : ReSekaiIcon.Mic, song ? G.AccentInk : G.TextDim, 16f);
				string kind = song ? "歌曲" : part.Kind == PartKind.Talk ? "谈话" : part.Kind == PartKind.Message ? "留言" : string.Empty;
				float kindWidth = G.Measure(kind, 12);
				G.Text(new Rect(row.xMax - 14f - kindWidth, row.y, kindWidth + 2f, row.height), kind, 12, G.TextFaint);
				G.Line(new Rect(row.x + 98f, row.y, row.width - 98f - kindWidth - 28f, row.height), part.Text, 14, G.TextColor, song);
			}
			G.EndScroll();
		}

		/// <summary>
		/// A live left part-way: one primary action, 继续观看 (with the time it continues from), and 从头开始 beside it.
		/// When the row is short 只下载 shrinks to its icon, then the time moves into the tip, so the audience switch
		/// keeps its place where it can.
		/// </summary>
		private void DrawResumeActions(ref G.Row row, VLResume.Spot spot, float h, bool compact)
		{
			string at = VLResume.FormatOffset(spot.OffsetMs);
			string where = string.IsNullOrEmpty(spot.Chapter) ? at : $"「{spot.Chapter}」{at}";
			string resumeTip = $"从上次离开的位置继续播放（{where}）";
			float room = row.Free - 120f;
			string hint = at;
			float resumeWidth = G.ButtonWidth("继续观看", ReSekaiIcon.Play, 15, h, null, ReSekaiIcon.None, hint, true, compact ? 16f : 26f);
			float restartWidth = G.ButtonWidth("从头开始", ReSekaiIcon.ChapterPrev, 14, h, null, ReSekaiIcon.None, null, true, compact ? 14f : 22f);
			float downloadWidth = G.ButtonWidth("只下载", ReSekaiIcon.Download, 14, h, null, ReSekaiIcon.None, null, true, compact ? 14f : 22f);
			bool downloadIcon = resumeWidth + restartWidth + downloadWidth + row.Gap * 2f > room;
			if (downloadIcon) downloadWidth = h;
			if (resumeWidth + restartWidth + downloadWidth + row.Gap * 2f > room)
			{
				hint = null;
				resumeWidth = G.ButtonWidth("继续观看", ReSekaiIcon.Play, 15, h, null, ReSekaiIcon.None, null, true, compact ? 16f : 26f);
			}
			if (G.Button(row.FromRight(resumeWidth), "继续观看", ReSekaiIcon.Play, G.Look.Accent, false, resumeTip, null, 15, ReSekaiIcon.None, hint))
			{
				PrepareAndEnterAsync(selected, true, spot.TimeMs).Forget();
			}
			if (G.Button(row.FromRight(restartWidth), "从头开始", ReSekaiIcon.ChapterPrev, G.Look.Panel, false, "从第一段开始播放", null, 14, ReSekaiIcon.None, null, true))
			{
				PrepareAndEnterAsync(selected, true).Forget();
			}
			if (G.Button(row.FromRight(downloadWidth), downloadIcon ? string.Empty : "只下载", ReSekaiIcon.Download, G.Look.Panel, false,
				downloadIcon ? "只下载：先下载好，以后再看" : "先下载好，以后再看", null, 14, ReSekaiIcon.None, null, true))
			{
				PrepareAndEnterAsync(selected, false).Forget();
			}
		}

		private void DrawActions(Rect r, bool compact)
		{
			float h = 48f;
			float y = r.center.y - h / 2f;
			var row = new G.Row(r.x, r.xMax, y, h, 12f);
			bool was = GUI.enabled;
			GUI.enabled = was && IsMasterLoaded;
			if (ResumeOfSelected(out VLResume.Spot spot))
			{
				DrawResumeActions(ref row, spot, h, compact);
			}
			else
			{
				float enterWidth = G.ButtonWidth("进入演出", ReSekaiIcon.Play, 15, h, null, ReSekaiIcon.None, null, true, compact ? 16f : 26f);
				if (G.Button(row.FromRight(enterWidth), "进入演出", ReSekaiIcon.Play, G.Look.Accent, false, null, null, 15)) PrepareAndEnterAsync(selected, true).Forget();
				float downloadWidth = G.ButtonWidth("只下载", ReSekaiIcon.Download, 14, h, null, ReSekaiIcon.None, null, true, compact ? 14f : 22f);
				if (G.Button(row.FromRight(downloadWidth), "只下载", ReSekaiIcon.Download, G.Look.Panel, false, "先下载好，以后再看", null, 14, ReSekaiIcon.None, null, true))
				{
					PrepareAndEnterAsync(selected, false).Forget();
				}
			}
			GUI.enabled = was;

			// The audience: the whole label toggles it.
			Rect toggle = row.Rest();
			if (toggle.width < 120f) return;
			if (G.Click(toggle, 0x4AD1, out _, out _))
			{
				includeAudience = !includeAudience;
				PlayerPrefs.SetInt(PrefAudience, includeAudience ? 1 : 0);
			}
			if (Event.current.type != EventType.Repaint) return;
			G.DrawSwitch(new Rect(toggle.x, toggle.center.y - 12f, 44f, 24f), includeAudience);
			float tx = toggle.x + 58f;
			if (compact || toggle.width < 250f)
			{
				G.Line(new Rect(tx, toggle.y, toggle.xMax - tx, toggle.height), "加载观众席", 14, G.TextColor, true);
			}
			else
			{
				G.Line(new Rect(tx, toggle.center.y - 20f, toggle.xMax - tx, 22f), "加载观众席", 14, G.TextColor, true);
				G.Line(new Rect(tx, toggle.center.y + 1f, toggle.xMax - tx, 18f), "关掉可以少下载、更流畅", 12, G.TextDim);
			}
		}
	}
}
