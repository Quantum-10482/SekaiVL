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

namespace ReSekai
{
	/// <summary>
	/// The remote tools of the player apps (SekaiVL, SekaiMV): playback, camera, keyframes, screenshot, characters,
	/// record, quality, and the player part of status. Times are seconds from the start of the content, performers are
	/// numbered from 1 as in the UI.
	/// </summary>
	public sealed partial class ReSekaiRemote
	{
		private IReSekaiPlayer guardPlayer;
		private ReSekaiRenderGuard renderGuard;

		partial void OnDestroying()
		{
			renderGuard?.Dispose();
		}

		/// <summary>The player's tools; each player app's Tools() lists them after its own (help, status, list, enter, exit).</summary>
		private static IEnumerable<Tool> PlayerTools() => new[]
		{
			new Tool { Name = "playback", Run = (r, c) => r.Playback(c),
				Schema = Schema("{\"action\":{\"type\":\"string\",\"enum\":[\"play\",\"pause\",\"seek\",\"speed\",\"step\",\"chapter\"]},"
					+ "\"time\":{\"type\":\"number\",\"description\":\"seek 的目标，秒\"},\"value\":{\"type\":\"number\",\"description\":\"speed 的倍速（0.25/0.5/0.75/1/2，" + ReSekaiPlayerApp.SpeedSound + "）、step 的帧数（±1）或 chapter 的章节序号\"}}", "action"),
				Description = ReSekaiPlayerApp.HasChapters ? "播放控制：播放、暂停、跳到某秒、倍速、逐帧、跳到章节。" : "播放控制：播放、暂停、跳到某秒、倍速、逐帧。" },
			new Tool { Name = "camera", Run = (r, c) => r.MoveCamera(c),
				Schema = Schema("{\"preset\":{\"type\":\"string\",\"enum\":[\"front\",\"close\",\"high\",\"left\",\"right\"]},"
					+ "\"position\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"相机位置 [x,y,z]，舞台中心在原点，y 向上，观众席在 " + (ReSekaiPlayerApp.FrontYaw == 0f ? "-z" : "+z") + "\"},"
					+ "\"look_at\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"看向的点 [x,y,z]\"},"
					+ "\"fov\":{\"type\":\"number\",\"description\":\"视野（FOV），度\"},\"roll\":{\"type\":\"number\"},"
					+ "\"follow\":{\"type\":\"integer\",\"description\":\"镜头看向第几个角色（只转向，不移动），0 为不看\"},"
					+ "\"track\":{\"type\":\"integer\",\"description\":\"跟拍第几个角色：镜头随这个角色在舞台上移动，方向固定对着舞台（不随角色转身），0 为停止跟拍（机位留在原处）\"},"
					+ "\"track_view\":{\"type\":\"string\",\"enum\":[\"front\",\"back\",\"left\",\"right\",\"top\"],\"description\":\"跟拍方向，以观众席为正面：front 面对面看脸，back 在身后、和角色同一朝向，left、right 两侧，top 俯视\"},"
					+ "\"track_distance\":{\"type\":\"number\",\"description\":\"跟拍距离，米（1.5–20，默认 5）\"},"
					+ "\"use_keyframes\":{\"type\":\"boolean\",\"description\":\"按用户的镜头关键帧运动\"}"
					+ (ReSekaiPlayerApp.HasOriginalCamera
						? ",\"original\":{\"type\":\"boolean\",\"description\":\"" + ReSekaiPlayer.Words("true 切回", ReSekaiPlayerApp.Noun, "自带运镜（其他参数不用给）") + "\"}}"
						: "}")),
				Description = ReSekaiPlayerApp.HasOriginalCamera
					? ReSekaiPlayer.Words("摆机位：切回", ReSekaiPlayerApp.Noun, "原镜头，或用自由镜头的预设、指定位置和朝向、视角、看向角色（follow）、跟拍角色（track）。摆机位会切到自由镜头并关掉关键帧路径，除非 use_keyframes 为 true；给 preset、position 或 look_at 会停止跟拍。")
					: "摆机位：预设、指定位置和朝向、视角、看向角色（follow）、跟拍角色（track）。改机位时会关掉关键帧路径，除非 use_keyframes 为 true；给 preset、position 或 look_at 会停止跟拍。" },
			new Tool { Name = "practice", Run = (r, c) => r.Practice(c),
				Schema = Schema("{\"mirror\":{\"type\":\"boolean\",\"description\":\"屏幕画面左右镜像（截图和录像不镜像）\"},"
					+ "\"loop_start\":{\"type\":\"number\",\"description\":\"循环起点，秒\"},\"loop_end\":{\"type\":\"number\",\"description\":\"循环终点，秒（给了起点和终点就打开循环）\"},"
					+ "\"loop\":{\"type\":\"boolean\",\"description\":\"打开或关闭区间循环（要已有起点和终点；打开时不在区间里会跳到起点）\"},"
					+ "\"clear_loop\":{\"type\":\"boolean\",\"description\":\"true 清除循环起点和终点\"},"
					+ "\"gap\":{\"type\":\"integer\",\"enum\":[0,1,2,3],\"description\":\"每次回到起点后暂停几秒并倒数，再接着放\"},"
					+ "\"resume_countdown\":{\"type\":\"boolean\",\"description\":\"暂停后按播放（界面按钮或空格）先倒数 3 秒再开始\"},"
					+ "\"resume\":{\"type\":\"boolean\",\"description\":\"true：暂停中现在倒数 3 秒后继续播放（不看 resume_countdown）\"},"
					+ "\"bookmark\":{\"type\":\"string\",\"enum\":[\"add\",\"rename\",\"delete\",\"clear\",\"loop\",\"go\"],\"description\":\"书签：add 在 time（默认当前时间）加，可带 label；rename、delete、go（跳过去）、loop（这一段到下一个书签设为循环并跳到开头）用 index；clear 全部删除\"},"
					+ "\"index\":{\"type\":\"integer\",\"description\":\"书签序号，从 1 开始\"},\"time\":{\"type\":\"number\",\"description\":\"秒\"},\"label\":{\"type\":\"string\",\"description\":\"书签名（最多 24 字）\"},"
					+ "\"member\":{\"type\":\"integer\",\"description\":\"练习的成员，从 1 开始，0 为不选\"},"
					+ "\"solo\":{\"type\":\"boolean\",\"description\":\"只显示 member 这一个人，其他成员不画出来（录像里也是）\"},"
					+ "\"stickers\":{\"type\":\"boolean\",\"description\":\"" + ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun, "原镜头叠在画面上的贴纸、文字和画框（自由镜头下总是隐藏）") + "\"},"
					+ "\"effects\":{\"type\":\"boolean\",\"description\":\"粒子和光斑特效\"},"
					+ "\"blur\":{\"type\":\"boolean\",\"description\":\"景深、柔焦、动感模糊和画面扭曲" + (ReSekaiPlayerApp.HasOriginalCamera ? "（自由镜头下总是关掉）" : "") + "\"},"
					+ "\"map\":{\"type\":\"boolean\",\"description\":\"走位图：屏幕上的俯视小图，圆点是成员站位，尖角是身体朝向（录像里没有）；打开时返回每个人的位置（on_stage 为 false 是这时不在台上或没有显示）、是否在画面里和相机的位置；centre 不是 [0,0] 时，画面在另一处布景，位置都从那里算起\"},"
					+ "\"map_camera\":{\"type\":\"boolean\",\"description\":\"走位图上画出相机和它拍到的范围（默认开）\"},"
					+ "\"map_size\":{\"type\":\"string\",\"enum\":[\"small\",\"medium\",\"large\"]},"
					+ "\"map_side\":{\"type\":\"string\",\"enum\":[\"auto\",\"top\",\"bottom\"],\"description\":\"走位图上观众在哪边；auto：镜像时在上，否则在下\"}}"),
				Description = "练习模式（学舞蹈用）：镜像、区间循环（重来前停顿倒数）、分段书签、只看一人、走位图、隐藏贴纸、特效和画面模糊。不给参数只返回当前状态。跟拍用 camera 的 track。循环点和书签按歌自动保存。" },
			new Tool { Name = "keyframes", Run = (r, c) => r.EditKeyframes(c),
				Schema = Schema("{\"action\":{\"type\":\"string\",\"enum\":[\"list\",\"set\",\"add\",\"update\",\"delete\",\"clear\",\"undo\",\"redo\",\"save_scheme\",\"load_scheme\",\"list_schemes\",\"delete_scheme\"],\"default\":\"list\"},"
					+ "\"keyframes\":{\"type\":\"array\",\"items\":{\"type\":\"object\"},\"description\":\"set：整套替换（一步可撤销）。每项 {time, position, look_at 或 forward, fov, roll, follow, ease}，格式同 list 的输出\"},"
					+ "\"name\":{\"type\":\"string\",\"description\":\"方案名（save_scheme、load_scheme、delete_scheme）\"},"
					+ "\"forward\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"镜头朝向 [x,y,z]，可代替 look_at\"},"
					+ "\"use_keyframes\":{\"type\":\"boolean\",\"description\":\"同时打开或关闭关键帧机位\"},"
					+ "\"index\":{\"type\":\"integer\",\"description\":\"关键帧序号，从 1 开始（update、delete）\"},"
					+ "\"time\":{\"type\":\"number\",\"description\":\"秒。add 默认为当前时间；update 时把关键帧移到这一秒\"},"
					+ "\"position\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"相机位置 [x,y,z]\"},"
					+ "\"look_at\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"看向的点 [x,y,z]\"},"
					+ "\"fov\":{\"type\":\"number\"},\"roll\":{\"type\":\"number\"},"
					+ "\"follow\":{\"type\":\"integer\",\"description\":\"跟随第几个角色，0 为不跟随\"},"
					+ "\"ease\":{\"type\":\"string\",\"enum\":[\"smooth\",\"linear\",\"ease\",\"cut\"],\"description\":\"从上一个关键帧到这一个怎么走：平滑、匀速、缓入缓出、硬切\"}}"),
				Description = "编辑镜头关键帧（和界面上的是同一份，自动保存）：list 列出、set 整套替换、add/update/delete 单个、clear、undo/redo，以及命名方案 save_scheme/load_scheme/list_schemes/delete_scheme。改用户的关键帧前先 save_scheme 备份。ease=cut 是切镜。" },
			new Tool { Name = "screenshot", Run = (r, c) => r.Screenshot(c),
				Schema = Schema("{\"time\":{\"type\":\"number\",\"description\":\"先暂停并跳到这一秒\"},\"width\":{\"type\":\"integer\",\"default\":960},"
					+ "\"ui\":{\"type\":\"boolean\",\"default\":false,\"description\":\"截整个屏幕（含界面），否则只截舞台画面\"}}"),
				Description = "截图（JPG），附带各角色名字、头部在图中的像素位置、世界坐标、离镜头的距离和脸的朝向（正面/侧面/背面）。HTTP 返回图片地址，MCP 直接返回图片。" },
			new Tool { Name = "save_screenshot", Run = (r, c) => r.SaveScreenshot(c),
				Schema = Schema("{\"time\":{\"type\":\"number\",\"description\":\"先暂停并跳到这一秒\"},"
					+ "\"format\":{\"type\":\"string\",\"enum\":[\"png\",\"jpg\"]},\"png16\":{\"type\":\"boolean\",\"description\":\"PNG 每通道 16 位\"},"
					+ "\"height\":{\"type\":\"integer\",\"enum\":[720,1080,1440,2160,2880,4320],\"description\":\"16:9 画面的高度\"},"
					+ "\"quality\":{\"type\":\"object\",\"description\":\"只用于这一张的画质，字段同 quality 工具\"}}"),
				Description = "存一张高画质截屏（不含界面）到图片文件夹或相册，返回保存位置。没给的项取截屏页里的设置；不影响播放和观看画质。只是想看画面用 screenshot。" },
			new Tool { Name = "characters", Run = (r, c) => r.Characters(c),
				Schema = Schema("{\"time\":{\"type\":\"number\",\"description\":\"秒；time、times、start/end 都不给就取当前时刻\"},"
					+ "\"times\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"一次取多个时刻\"},"
					+ "\"start\":{\"type\":\"number\"},\"end\":{\"type\":\"number\"},\"step\":{\"type\":\"number\",\"default\":0.5,\"description\":\"和 start、end 一起用：每隔多少秒取一次\"},"
					+ "\"width\":{\"type\":\"integer\",\"default\":960,\"description\":\"head_px 按这个宽度的画面算\"}}"),
				Description = "不截图，取各角色的头部和腰部位置、脸的朝向，以及在机位画面里的位置；一次最多 200 个时刻，每个约 0.05–0.3 秒（看画质设置），比截图快得多。开着关键帧机位时，每个时刻的机位按关键帧算，可以用来检查整段运镜的构图。" },
			new Tool { Name = "record", Run = (r, c) => r.Record(c),
				Schema = Schema("{\"action\":{\"type\":\"string\",\"enum\":[\"start\",\"cancel\"],\"default\":\"start\"},"
					+ "\"start\":{\"type\":\"number\",\"description\":\"秒\"},\"end\":{\"type\":\"number\",\"description\":\"秒\"},"
					+ "\"format\":{\"type\":\"string\",\"enum\":[\"mp4\",\"jpg\",\"png\"],\"default\":\"mp4\"},"
					+ "\"height\":{\"type\":\"integer\",\"enum\":[360,540,720,1080,1440,2160,2880,4320],\"default\":1080,\"description\":\"360、540 只用于 jpg/png（分析用）\"},\"fps\":{\"type\":\"integer\",\"enum\":[30,60],\"default\":60},"
					+ "\"output_dir\":{\"type\":\"string\",\"description\":\"只用于这一次的输出文件夹（完整路径）；不给就用程序设置里的\"},"
					+ "\"audio\":{\"type\":\"boolean\",\"default\":true,\"description\":\"" + (ReSekaiPlayerApp.HasLipSync ? "录声音和 MC 口型" : "录声音") + "，要先实时播放一遍\"},"
					+ "\"use_keyframes\":{\"type\":\"boolean\",\"default\":false,\"description\":\"按用户的镜头关键帧运动，否则用当前机位\"},"
					+ "\"quality\":{\"type\":\"object\",\"description\":\"只用于这一次的画质，字段同 quality 工具；没给的取录制画质\"},"
					+ "\"jitter\":{\"type\":\"integer\",\"enum\":[2,3,4],\"description\":\"测试用：强制每帧分 n×n 次渲染合成（平时只在显卡内存不够时自动用）\"},"
					+ "\"panorama\":{\"type\":\"string\",\"enum\":[\"none\",\"360\",\"180\",\"vr180\",\"360_3d\"],\"default\":\"none\",\"description\":\"全景：360 单眼 2:1、180 单眼 1:1、vr180 左右眼并排 2:1、360_3d 左眼在上 1:1；以机位为中心、朝机位水平方向。全景时 height 取 360/vr180: 1920、2880、3840，180: 1920、2880、3840，360_3d: 3840、5760\"},"
					+ "\"ipd\":{\"type\":\"number\",\"default\":6.4,\"description\":\"3D 全景的两眼距离（厘米）\"}}"),
				Description = "录制视频或图片序列，用当前机位（或跟随设置）。立刻返回，用 status 看进度和输出路径；cancel 会保留已渲染的部分（编码器 10 秒内收不完尾就不保留）。" },
			new Tool { Name = "perf", Run = (r, c) => r.Perf(c),
				Schema = Schema("{\"seconds\":{\"type\":\"number\",\"default\":5,\"description\":\"测多少秒（1–30）\"},"
					+ "\"from\":{\"type\":\"number\",\"description\":\"先跳到这一秒再播放测量；不给就从当前位置\"},"
					+ "\"uncapped\":{\"type\":\"boolean\",\"default\":false,\"description\":\"测量时不限 60 帧，看真实能跑多快\"},"
					+ "\"disable\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"description\":\"测量期间停用这些类型的脚本（类型名），测完恢复；用来看它们各占多少\"},"
					+ "\"display_height\":{\"type\":\"integer\",\"description\":\"测量期间的观看分辨率高度（如 1080、2160），测完恢复\"},"
					+ "\"quality\":{\"type\":\"object\",\"description\":\"测量期间的观看画质，字段同 quality 工具，测完恢复\"}}"),
				Description = "性能测量：播放若干秒，统计每帧耗时（整帧、CPU 主线程、渲染线程、GPU，毫秒）和绘制调用数。测完恢复原来的暂停状态。" },
			new Tool { Name = "quality", Run = (r, c) => r.Quality(c),
				Schema = Schema("{\"target\":{\"type\":\"string\",\"enum\":[\"preview\",\"record\"],\"default\":\"preview\",\"description\":\"改观看画质还是录制画质\"},"
					+ "\"preset\":{\"type\":\"string\",\"enum\":[\"original\",\"high\",\"best\",\"extreme\"],\"description\":\"先套用预设（原版/高/最佳/极限），再改下面给出的项\"},"
					+ "\"super_sample\":{\"type\":\"number\",\"description\":\"超采样倍数 1–4（按输出尺寸的这个倍数渲染再缩小）\"},\"smaa\":{\"type\":\"boolean\"},"
					+ "\"aniso\":{\"type\":\"integer\",\"enum\":[0,2,4,8,16]},"
					+ "\"lod_bias\":{\"type\":\"number\",\"description\":\"模型细节，游戏原值 0.3\"},\"bloom\":{\"type\":\"number\",\"description\":\"泛光倍数，1 为原样\"},"
					+ "\"dither\":{\"type\":\"boolean\"},\"monitor\":{\"type\":\"integer\",\"enum\":[0,1,2,3],\"description\":\"" + ReSekaiPlayerApp.MonitorHelp + "\"},"
					+ "\"codec\":{\"type\":\"string\",\"enum\":[\"h264\",\"h265\",\"h265_gpu\"],\"description\":\"h265_gpu 用显卡（NVIDIA）或 Mac 的编码芯片，快得多\"},\"crf\":{\"type\":\"integer\",\"description\":\"0–51，越小越清晰\"},"
					+ "\"ten_bit\":{\"type\":\"boolean\"},\"chroma444\":{\"type\":\"boolean\"},\"encoder_preset\":{\"type\":\"string\",\"enum\":[\"fast\",\"medium\",\"slow\",\"veryslow\"]},"
					+ "\"png16\":{\"type\":\"boolean\",\"description\":\"PNG 序列存 16 位\"},"
					+ "\"encoder_args\":{\"type\":\"string\",\"description\":\"附加编码参数（仅 record），ffmpeg 写法，例如 -maxrate 40M -bufsize 80M；接在其他设置之后，同一项以它为准。只接受调整编码器的选项，空字符串为清除\"},"
					+ "\"frame_rate\":{\"type\":\"integer\",\"description\":\"观看帧率（仅 preview）：60 为游戏原版；另可选 30，以及不超过显示器刷新率的 120、144、165 和显示器本身的刷新率\"},"
					+ "\"hdr\":{\"type\":\"integer\",\"enum\":[0,1,2,3],\"description\":\"MP4 的动态范围（仅 record）：0 SDR，1 HDR10，2 HLG，3 杜比视界（HLG 加杜比视界元数据，仅 macOS）\"},"
					+ "\"hdr_peak\":{\"type\":\"integer\",\"description\":\"HDR 高光峰值，尼特（250–1000，界面提供 400、600、1000）；preview 与 record 各有一份，分别用于 HDR 显示和 HDR 视频\"},"
					+ "\"hdr_display\":{\"type\":\"boolean\",\"description\":\"HDR 显示（实验，仅 preview）：显示器切到 HDR 输出，高光按 hdr_peak 扩展；需要支持 HDR 输出的版本和显示器\"},"
					+ "\"hdr_bloom\":{\"type\":\"number\",\"description\":\"HDR 下的泛光倍数（0–2，乘在 bloom 上），仅在 HDR 显示或录制 HDR 视频时起作用\"}}"),
				Description = "查看或修改画质：观看用一套（要实时），录制用一套（不在乎速度）。不给参数只返回当前设置。" },
			new Tool { Name = "vr", Run = (r, c) => r.VR(c),
				Schema = Schema("{\"mode\":{\"type\":\"string\",\"enum\":[\"off\",\"preview\",\"steamvr\"],\"description\":\"preview 在窗口里左右眼并排，steamvr 送到头显\"},"
					+ "\"scale\":{\"type\":\"integer\",\"enum\":[0,1,2,3],\"description\":\"清晰度：低、中、高、超高\"},"
					+ "\"smooth_turn\":{\"type\":\"boolean\",\"description\":\"右摇杆转身：true 连续转，false 每次 30°\"},"
					+ "\"wait\":{\"type\":\"number\",\"default\":0,\"description\":\"开 steamvr 时最多等它启动好多少秒（0–30）\"},"
					+ "\"action\":{\"type\":\"string\",\"enum\":[\"next_spot\",\"prev_spot\",\"recenter\",\"turn_left\",\"turn_right\"],\"description\":\"换观看位置、回到当前位置的起点、转身 30°\"},"
					+ "\"move\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"沿视线水平走 [右, 上, 前]，米\"},"
					+ "\"look\":{\"type\":\"array\",\"items\":{\"type\":\"number\"},\"description\":\"[转身度数（正为向右）, 抬头低头度数（正为低头，只用于预览）]\"},"
					+ "\"snapshot\":{\"type\":\"boolean\",\"default\":false,\"description\":\"返回窗口里的左右眼画面（JPG）\"},"
					+ "\"width\":{\"type\":\"integer\",\"default\":1280,\"description\":\"snapshot 的宽度\"},"
					+ "\"show\":{\"type\":\"object\",\"properties\":{\"characters\":{\"type\":\"boolean\"},\"effects\":{\"type\":\"boolean\"},\"audience\":{\"type\":\"boolean\"},\"stage\":{\"type\":\"boolean\"},\"screens\":{\"type\":\"boolean\"}},"
					+ "\"description\":\"VR 画面里显示哪些部分：角色、特效、观众、舞台、舞台屏幕；只给要改的（记住到下次）\"}}"),
				Description = "VR（仅 Windows）：开关预览或 SteamVR、换观看位置、走动转身、选 VR 里显示的部分，返回状态（每眼分辨率、帧率、头显刷新率、送给 SteamVR 的帧数和错误码、手柄是否连上、头的位置和朝向）。" },
			new Tool { Name = "spatial_audio", Run = (r, c) => r.SpatialAudio(c),
				Schema = Schema("{\"mode\":{\"type\":\"string\",\"enum\":[\"off\",\"front\",\"camera\"],\"description\":\"off 关闭；front 两只虚拟音箱固定在前方左右 30°；camera 音箱在舞台上，随镜头位置和朝向变化\"},"
					+ "\"head_tracking\":{\"type\":\"boolean\",\"description\":\"AirPods 头部追踪（实验，不保存；测试运行中音频库不开启）\"}}"),
				Description = "耳机空间音频（只在 macOS）：现场声音（歌曲、MC、观众声，整体混音）的左右声道作为两只虚拟音箱。只影响收听，录像和导出仍是原立体声。这里改的只用于这次运行，不保存。不给参数只返回当前状态。" },
		};

		/// <summary>The player part of status, after the app's own screen and content fields.</summary>
		private static void PlayerStatus(JObject o, IReSekaiPlayer p)
		{
			o["phase"] = p.Phase.ToString();
			if (p.Phase == ReSekaiPlayerPhase.Loading) o["loading"] = $"{p.LoadingText} {p.LoadingProgress:P0}";
			if (p.Phase == ReSekaiPlayerPhase.Failed) o["error"] = p.FailureText;
			if (p.Phase == ReSekaiPlayerPhase.Ready)
			{
				ReSekaiClock clock = p.Clock;
				o["time"] = Sec(clock.CurrentTimeMs - clock.StartMs);
				o["duration"] = Sec(clock.EndMs - clock.StartMs);
				o["paused"] = clock.IsPaused;
				o["speed"] = clock.PlaybackSpeed;
				var chapters = new JArray();
				var playing = p.ReplayTimeline.GetChapterAt(clock.CurrentTimeMs);
				for (int i = 0; i < p.ReplayTimeline.Chapters.Count; i++)
				{
					var ch = p.ReplayTimeline.Chapters[i];
					chapters.Add(new JObject { ["index"] = i, ["label"] = ch.label, ["start"] = Sec(ch.startMs - clock.StartMs), ["end"] = Sec(ch.endMs - clock.StartMs), ["current"] = ch == playing });
				}
				o["chapters"] = chapters;
				o["characters"] = p.CharacterCount;
				o["cast"] = Cast(p);
				o["camera"] = CameraState(p);
				if (ReSekaiSpatialAudio.Supported) o["spatial_audio"] = ReSekaiSpatialAudio.Describe();
				ReSekaiPractice practice = ReSekaiPractice.Of(p);
				if (practice != null) o["practice"] = PracticeState(p, practice);
				o["quality"] = new JObject
				{
					["active"] = p.ActiveQuality?.Summary(), ["output_size"] = new JArray(p.CurrentOutputSize.x, p.CurrentOutputSize.y),
					["render_size"] = new JArray(p.RenderSize.x, p.RenderSize.y)
				};
				ReSekaiOfflineRecorder rec = p.Recorder;
				o["recorder"] = new JObject
				{
					["busy"] = rec.IsBusy, ["stage"] = rec.CurrentStage.ToString(), ["progress"] = Math.Round(rec.Progress, 3), ["status"] = rec.StatusText,
					["last_result"] = rec.LastResult, ["last_output"] = rec.LastOutputPath, ["last_ok"] = rec.LastSucceeded
				};
			}
		}

		private static IReSekaiPlayer Player() => ReSekaiPlayer.Current;

		private static IReSekaiPlayer ReadyPlayer()
		{
			IReSekaiPlayer player = Player();
			if (player == null || player.Phase != ReSekaiPlayerPhase.Ready) throw new InvalidOperationException($"没有在播放的{ReSekaiPlayer.Words(ReSekaiPlayerApp.Noun)}（先 {ReSekaiPlayerApp.EnterTool}，等 status 的 phase 为 Ready）");
			return player;
		}

		private static IReSekaiPlayer IdlePlayer()
		{
			IReSekaiPlayer player = ReadyPlayer();
			if (player.IsRecorderBusy) throw new InvalidOperationException("正在录制（可以 record action=cancel）");
			return player;
		}

		private static double Sec(long ms) => Math.Round(ms / 1000.0, 2);

		private static long Ms(IReSekaiPlayer player, JToken seconds) => player.Clock.StartMs + (long)Math.Round((double)seconds * 1000.0);

		private static JArray Vec(Vector3 v, int digits = 2) => new JArray(Math.Round(v.x, digits), Math.Round(v.y, digits), Math.Round(v.z, digits));

		private static Vector3 ToVec(JToken token)
		{
			if (!(token is JArray a) || a.Count != 3) throw new ArgumentException("坐标要写成 [x,y,z]");
			return new Vector3((float)a[0], (float)a[1], (float)a[2]);
		}

		private static JObject CameraState(IReSekaiPlayer p)
		{
			ReSekaiFreeCamera cam = p.FreeCamera;
			Camera main = p.MainCamera;
			var o = new JObject
			{
				["position"] = Vec(main.transform.position),
				["forward"] = Vec(main.transform.forward),
				["fov"] = Math.Round(main.fieldOfView, 1),
				["follow"] = cam.LockOnCharacterIndex + 1,
				["track"] = cam.TrackCharacterIndex + 1,
				["keyframes"] = p.ReplayTimeline.Keyframes.Count,
				["use_keyframes"] = p.ReplayTimeline.PathPlaybackEnabled
			};
			if (ReSekaiPlayerApp.HasOriginalCamera)
			{
				o["mode"] = p.UseOriginalCamera ? "original" : "free";
			}
			if (cam.TrackCharacterIndex >= 0)
			{
				o["track_view"] = ReSekaiFreeCamera.TrackViewKeys[(int)cam.TrackViewMode];
				o["track_distance"] = Math.Round(cam.TrackDistance, 2);
			}
			return o;
		}

		private static JObject PracticeState(IReSekaiPlayer p, ReSekaiPractice practice)
		{
			long origin = p.Clock.StartMs;
			var marks = new JArray();
			for (int i = 0; i < practice.Bookmarks.Count; i++)
			{
				var b = practice.Bookmarks[i];
				marks.Add(new JObject { ["index"] = i + 1, ["time"] = Math.Round((b.timeMs - origin) / 1000.0, 3), ["label"] = b.label });
			}
			return new JObject
			{
				["mirror"] = practice.Mirror,
				["loop"] = new JObject
				{
					["enabled"] = practice.LoopEnabled, ["active"] = practice.LoopActive, ["gap"] = practice.GapSec,
					["start"] = practice.LoopStartMs >= 0L ? (JToken)Math.Round((practice.LoopStartMs - origin) / 1000.0, 3) : null,
					["end"] = practice.HasLoopRange ? (JToken)Math.Round((practice.LoopEndMs - origin) / 1000.0, 3) : null
				},
				["counting_down"] = practice.CountingDown, ["countdown_kind"] = practice.CountingDown ? (practice.CountdownIsResume ? "resume" : "loop") : null,
				["countdown_effect"] = practice.CountdownEffect != null, ["countdown_view"] = practice.CountdownDebug, ["resume_countdown"] = practice.ResumeCountdown,
				["bookmarks"] = marks,
				["member"] = practice.Member + 1, ["solo"] = practice.Solo,
				["stickers"] = practice.StickersShown, ["has_stickers"] = practice.HasStickers, ["effects"] = practice.EffectsShown,
				["hidden_renderers"] = practice.HiddenCount,
				["blur"] = practice.BlurShown, ["blur_removed"] = practice.BlurOut, ["blur_now"] = BlurList(practice.BlurNow),
				["map"] = MapState(p, practice)
			};
		}

		private static readonly string[] MapSizes = { "small", "medium", "large" };
		private static readonly string[] MapSides = { "auto", "top", "bottom" };

		/// <summary>
		/// The stage map; a member's x is to the audience's right, y away from them, facing 0 straight at them, 90 to their
		/// right. The camera's the same, with its height and how far it looks down. All from centre: 0, 0, or another set's place.
		/// </summary>
		private static JObject MapState(IReSekaiPlayer p, ReSekaiPractice practice)
		{
			var o = new JObject
			{
				["shown"] = ReSekaiStageMap.Shown, ["size"] = MapSizes[ReSekaiStageMap.Size], ["side"] = MapSides[(int)ReSekaiStageMap.AudienceSide],
				["audience"] = ReSekaiStageMap.AudienceAtTop(practice.Mirror) ? "top" : "bottom"
			};
			if (!ReSekaiStageMap.Shown) return o;
			ReSekaiStageMap.FindCentre(p);
			Vector2 centre = ReSekaiStageMap.Centre;
			o["centre"] = new JArray(centre.x, centre.y);
			bool seen = ReSekaiStageMap.TryReadCamera(p, out ReSekaiStageMap.View camera);
			var members = new JArray();
			for (int i = 0; i < p.CharacterCount; i++)
			{
				var m = new JObject { ["n"] = i + 1 };
				m["on_stage"] = ReSekaiStageMap.TryRead(p, i, out Vector2 at, out Vector2 facing);
				m["x"] = Math.Round(at.x, 2);
				m["y"] = Math.Round(at.y, 2);
				m["in_picture"] = (bool)m["on_stage"] && seen && ReSekaiStageMap.InPicture(camera, centre.x + at.x, centre.y + at.y);
				m["facing"] = facing == Vector2.zero ? null : (JToken)Mathf.RoundToInt(Mathf.Atan2(facing.x, -facing.y) * Mathf.Rad2Deg);
				members.Add(m);
			}
			o["members"] = members;
			if (seen)
			{
				o["camera"] = new JObject
				{
					["shown"] = ReSekaiStageMap.CameraShown, ["x"] = Math.Round(camera.At.x - centre.x, 2), ["y"] = Math.Round(camera.At.y - centre.y, 2), ["height"] = Math.Round(camera.Height, 2),
					["facing"] = Mathf.RoundToInt(Mathf.DeltaAngle(0f, 180f - camera.Yaw)), ["down"] = Mathf.RoundToInt(camera.Pitch), ["fov"] = Math.Round(camera.FieldOfView, 1)
				};
			}
			return o;
		}

		private static JArray BlurList(int bits)
		{
			var list = new JArray();
			for (int i = 0; i < ReSekaiPractice.BlurKinds.Length; i++)
			{
				if ((bits & (1 << i)) != 0) list.Add(ReSekaiPractice.BlurKinds[i]);
			}
			return list;
		}

		/// <summary>Name from the game's character table (e.g. 初音ミク); null when the table is not loaded.</summary>
		private static string CharacterName(int id)
		{
			try
			{
				MasterGameCharacter m = CP.SingletonMonoBehaviour<MasterDataManager>.Instance?.GetMasterGameCharacter(id);
				string name = m != null ? (m.firstName ?? string.Empty) + (m.givenName ?? string.Empty) : string.Empty;
				return name.Length > 0 ? name : null;
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static JArray Cast(IReSekaiPlayer p)
		{
			var list = new JArray();
			for (int i = 0; i < p.CharacterCount; i++)
			{
				Sekai.Core.CharacterModel ch = p.GetCharacterAtIndex(i);
				if (ch == null) continue;
				var member = new JObject { ["n"] = i + 1, ["id"] = ch.CharacterDataId, ["name"] = CharacterName(ch.CharacterDataId) };
				if (!ReSekaiStageMap.IsShown(p.GetShownCharacterAtIndex(i))) member["shown"] = false;
				list.Add(member);
			}
			return list;
		}

		/// <summary>
		/// One performer as the camera sees them. facing compares where the face points (the game's own face-front
		/// direction) with the direction to the camera: front above 0.5, back below -0.3.
		/// </summary>
		private static JObject DescribeCharacter(int index, Sekai.Core.CharacterModel ch, Camera cam, int width, int height)
		{
			Vector3 head = ch.HeadJoint != null ? ch.HeadJoint.transform.position : ch.transform.position + Vector3.up * 1.4f;
			Vector3 view = cam.WorldToViewportPoint(head);
			bool inPicture = view.z > 0f && view.x >= 0f && view.x <= 1f && view.y >= 0f && view.y <= 1f;
			var o = new JObject
			{
				["n"] = index + 1, ["id"] = ch.CharacterDataId, ["name"] = CharacterName(ch.CharacterDataId),
				["head_world"] = Vec(head),
				["hip_world"] = ch.Hip != null ? Vec(ch.Hip.transform.position) : null,
				["head_px"] = inPicture ? new JArray(Mathf.RoundToInt(view.x * width), Mathf.RoundToInt((1f - view.y) * height)) : null,
				["distance"] = Math.Round(view.z, 2)
			};
			if (ch.HeadTransform != null)
			{
				Vector3 face = ch.HeadTransform.forward;
				Vector3 toCamera = cam.transform.position - head;
				float dot = toCamera.sqrMagnitude > 1e-6f ? Vector3.Dot(face.normalized, toCamera.normalized) : 0f;
				o["face_dir"] = new JArray(Math.Round(face.x, 2), Math.Round(face.y, 2), Math.Round(face.z, 2));
				o["facing"] = dot > 0.5f ? "front" : dot < -0.3f ? "back" : "side";
				o["facing_dot"] = Math.Round(dot, 2);
			}
			return o;
		}

		private IEnumerator Playback(Call c)
		{
			IReSekaiPlayer p = IdlePlayer();
			string action = (string)c.Args["action"];
			JToken value = c.Args["value"];
			switch (action)
			{
				case "play": p.SetPaused(false); break;
				case "pause": p.SetPaused(true); break;
				case "seek":
					if (c.Args["time"] == null) throw new ArgumentException("seek 需要 time");
					p.Seek(Ms(p, c.Args["time"]));
					break;
				case "speed":
					float speed = value != null ? (float)value : 1f;
					if (!ReSekaiPlayerHud.Speeds.Contains(speed)) throw new ArgumentException("倍速只能是 " + string.Join("、", ReSekaiPlayerHud.Speeds));
					p.SetSpeed(speed);
					break;
				case "step": p.StepFrame(value != null && (double)value < 0 ? -1 : 1); break;
				case "chapter":
					int index = value != null ? (int)value : -1;
					if (index < 0 || index >= p.ReplayTimeline.Chapters.Count) throw new ArgumentException("章节序号不对，见 status 的 chapters");
					p.Seek(p.ReplayTimeline.Chapters[index].startMs);
					break;
				default: throw new ArgumentException("action 不对");
			}
			for (int i = 0; i < 3; i++) yield return null;
			c.Json(new JObject
			{
				["time"] = Sec(p.Clock.CurrentTimeMs - p.Clock.StartMs), ["paused"] = p.Clock.IsPaused, ["speed"] = p.Clock.PlaybackSpeed,
				["chapter"] = p.ReplayTimeline.GetChapterAt(p.Clock.CurrentTimeMs)?.label
			});
		}

		private IEnumerator MoveCamera(Call c)
		{
			IReSekaiPlayer p = IdlePlayer();
			ReSekaiFreeCamera cam = p.FreeCamera;
			JObject a = c.Args;
			if (ReSekaiPlayerApp.HasOriginalCamera && (bool?)a["original"] == true)
			{
				p.UseOriginalCamera = true;
				for (int i = 0; i < 2; i++) yield return null;
				c.Json(CameraState(p));
				yield break;
			}
			// Placing the camera takes it over from the content's own camera (SekaiMV), starting from where that camera is.
			bool tracks = a["track"] != null || a["track_view"] != null || a["track_distance"] != null;
			if (a["preset"] != null || a["position"] != null || a["look_at"] != null || a["fov"] != null || a["roll"] != null || a["follow"] != null || tracks)
			{
				p.UseOriginalCamera = false;
			}
			bool moved = false;
			string preset = (string)a["preset"];
			if (preset != null)
			{
				ReSekaiFreeCamera.Preset found = ReSekaiFreeCamera.Presets.FirstOrDefault(x => x.Key == preset);
				if (found.Key == null) throw new ArgumentException("没有这个预设");
				cam.ApplyPreset(found);
				moved = true;
			}
			if (a["position"] != null)
			{
				cam.Position = ToVec(a["position"]);
				moved = true;
			}
			if (a["look_at"] != null)
			{
				cam.LockOnCharacterIndex = -1;
				cam.LookAtPoint(ToVec(a["look_at"]));
				moved = true;
			}
			if (a["fov"] != null) cam.FieldOfView = Mathf.Clamp((float)a["fov"], 10f, 110f);
			if (a["roll"] != null) cam.Roll = Mathf.Clamp((float)a["roll"], -45f, 45f);
			if (a["follow"] != null)
			{
				int follow = (int)a["follow"];
				if (follow < 0 || follow > p.CharacterCount) throw new ArgumentException($"follow 要在 0 到 {p.CharacterCount} 之间");
				cam.LockOnCharacterIndex = follow - 1;
				if (follow > 0) cam.StopTracking();
				moved = true;
			}
			if (tracks)
			{
				if (a["position"] != null || a["look_at"] != null || a["preset"] != null) throw new ArgumentException("track 不能和 preset、position、look_at 一起给");
				ReSekaiFreeCamera.TrackView view = cam.TrackViewMode;
				if (a["track_view"] != null)
				{
					int v = Array.IndexOf(ReSekaiFreeCamera.TrackViewKeys, (string)a["track_view"]);
					if (v < 0) throw new ArgumentException("track_view 只能是 front、back、left、right、top");
					view = (ReSekaiFreeCamera.TrackView)v;
				}
				int track = a["track"] != null ? (int)a["track"] : cam.TrackCharacterIndex + 1;
				if (track < 0 || track > p.CharacterCount) throw new ArgumentException($"track 要在 0 到 {p.CharacterCount} 之间");
				if (track == 0 && a["track"] == null) throw new ArgumentException("没有在跟拍，先给 track（第几个角色）");
				if (track > 0)
				{
					cam.StartTracking(track - 1, view);
					// Naming the view again turns back to it after going round by hand.
					if (a["track_view"] != null) cam.ResetTrackAngle();
				}
				else cam.StopTracking();
				// Starting to track sets its own field of view; one given in the same call wins.
				if (a["fov"] != null) cam.FieldOfView = Mathf.Clamp((float)a["fov"], 10f, 110f);
				if (a["track_distance"] != null) cam.TrackDistance = Mathf.Clamp((float)a["track_distance"], ReSekaiFreeCamera.MinTrackDistance, ReSekaiFreeCamera.MaxTrackDistance);
				moved = true;
			}
			if (a["use_keyframes"] != null) p.ReplayTimeline.PathPlaybackEnabled = (bool)a["use_keyframes"];
			else if (moved || a["fov"] != null || a["roll"] != null) p.ReplayTimeline.PathPlaybackEnabled = false;
			for (int i = 0; i < 2; i++) yield return null;
			c.Json(CameraState(p));
		}

		private IEnumerator Practice(Call c)
		{
			IReSekaiPlayer p = IdlePlayer();
			ReSekaiPractice practice = ReSekaiPractice.Of(p) ?? throw new InvalidOperationException("练习模式不可用");
			JObject a = c.Args;
			// Checked before anything changes, so a refused call leaves everything as it was.
			int member = a["member"] != null ? (int)a["member"] : practice.Member + 1;
			if (member < 0 || member > p.CharacterCount) throw new ArgumentException($"member 要在 0 到 {p.CharacterCount} 之间");
			// No member, no solo: member 0 alone ends it.
			bool solo = (bool?)a["solo"] ?? (member > 0 && practice.Solo);
			if (solo && member == 0) throw new ArgumentException("solo 需要先选 member");
			if (a["gap"] != null && (a["gap"].Type != JTokenType.Integer || Array.IndexOf(ReSekaiPractice.Gaps, (int)a["gap"]) < 0))
			{
				throw new ArgumentException("gap 只能是 0、1、2、3（整秒）");
			}
			int mapSize = a["map_size"] != null ? Array.IndexOf(MapSizes, (string)a["map_size"]) : ReSekaiStageMap.Size;
			if (mapSize < 0) throw new ArgumentException("map_size 只能是 small、medium、large");
			int mapSide = a["map_side"] != null ? Array.IndexOf(MapSides, (string)a["map_side"]) : (int)ReSekaiStageMap.AudienceSide;
			if (mapSide < 0) throw new ArgumentException("map_side 只能是 auto、top、bottom");
			if ((bool?)a["resume"] == true && (!p.Clock.IsPaused || practice.CountingDown)) throw new InvalidOperationException("resume 要在暂停中、且没有在倒数时用");
			if (a["mirror"] != null) practice.Mirror = (bool)a["mirror"];
			if (a["gap"] != null) practice.GapSec = (int)a["gap"];
			if (a["resume_countdown"] != null) practice.ResumeCountdown = (bool)a["resume_countdown"];
			if ((bool?)a["clear_loop"] == true) practice.ClearLoop();
			if (a["loop_start"] != null && a["loop_end"] != null)
			{
				long start = Ms(p, a["loop_start"]), end = Ms(p, a["loop_end"]);
				if (end - start < ReSekaiPractice.MinLoopMs) throw new ArgumentException("loop_end 要比 loop_start 至少晚 0.3 秒");
				if (start < p.Clock.StartMs || end > p.Clock.EndMs) throw new ArgumentException($"循环超出{ReSekaiPlayerApp.Span}范围");
				practice.SetLoopRange(start, end);
			}
			else if (a["loop_start"] != null) practice.SetLoopStart(Ms(p, a["loop_start"]));
			else if (a["loop_end"] != null) practice.SetLoopEnd(Ms(p, a["loop_end"]));
			if (a["loop"] != null)
			{
				bool on = (bool)a["loop"];
				if (!practice.SetLoopEnabled(on)) throw new InvalidOperationException("还没有循环起点和终点（loop_start、loop_end）");
				long now = p.Clock.CurrentTimeMs;
				if (on && (now < practice.LoopStartMs || now >= practice.LoopEndMs)) p.Seek(practice.LoopStartMs);
			}
			string bookmark = (string)a["bookmark"];
			if (bookmark != null)
			{
				int BookmarkIndex()
				{
					if (a["index"] == null) throw new ArgumentException("需要 index（从 1 开始）");
					int index = (int)a["index"];
					if (index < 1 || index > practice.Bookmarks.Count) throw new ArgumentException($"index 要在 1 到 {practice.Bookmarks.Count} 之间");
					return index - 1;
				}
				switch (bookmark)
				{
					case "add":
						long t = a["time"] != null ? Ms(p, a["time"]) : p.Clock.CurrentTimeMs;
						if (t < p.Clock.StartMs || t > p.Clock.EndMs) throw new ArgumentException($"time 超出{ReSekaiPlayerApp.Span}范围");
						practice.AddBookmark(t, (string)a["label"]);
						break;
					case "rename":
						if (ReSekaiPractice.CleanLabel((string)a["label"]).Length == 0) throw new ArgumentException("需要 label");
						practice.RenameBookmark(BookmarkIndex(), (string)a["label"]);
						break;
					case "delete": practice.RemoveBookmark(BookmarkIndex()); break;
					case "clear": practice.ClearBookmarks(); break;
					case "go": p.Seek(practice.Bookmarks[BookmarkIndex()].timeMs); break;
					case "loop": practice.LoopSection(BookmarkIndex()); break;
					default: throw new ArgumentException("bookmark 只能是 add、rename、delete、clear、loop、go");
				}
			}
			if (a["member"] != null || a["solo"] != null) practice.SetMember(member - 1, solo);
			if (a["stickers"] != null) practice.StickersShown = (bool)a["stickers"];
			if (a["effects"] != null) practice.EffectsShown = (bool)a["effects"];
			if (a["blur"] != null) practice.BlurShown = (bool)a["blur"];
			if (a["map"] != null) ReSekaiStageMap.Shown = (bool)a["map"];
			if (a["map_camera"] != null) ReSekaiStageMap.CameraShown = (bool)a["map_camera"];
			if (a["map_size"] != null) ReSekaiStageMap.Size = mapSize;
			if (a["map_side"] != null) ReSekaiStageMap.AudienceSide = (ReSekaiStageMap.Side)mapSide;
			if ((bool?)a["resume"] == true) practice.StartResumeCountdown();
			// The hiding is applied at the end of the next frame.
			for (int i = 0; i < 3; i++) yield return null;
			JObject state = PracticeState(p, practice);
			state["time"] = Sec(p.Clock.CurrentTimeMs - p.Clock.StartMs);
			state["paused"] = p.Clock.IsPaused;
			c.Json(state);
		}

		private static readonly string[] EaseNames = { "smooth", "linear", "ease", "cut" };

		private static ReSekaiReplayTimeline.KeyEase ParseEase(JToken token)
		{
			int i = Array.IndexOf(EaseNames, ((string)token ?? string.Empty).ToLowerInvariant());
			if (i < 0) throw new ArgumentException("ease 只能是 smooth、linear、ease、cut");
			return (ReSekaiReplayTimeline.KeyEase)i;
		}

		private static ReSekaiReplayTimeline.CameraKeyframe KeyAt(ReSekaiReplayTimeline tl, JObject a)
		{
			if (a["index"] == null) throw new ArgumentException("需要 index（从 1 开始）");
			int index = (int)a["index"];
			if (index < 1 || index > tl.Keyframes.Count) throw new ArgumentException($"index 要在 1 到 {tl.Keyframes.Count} 之间");
			return tl.Keyframes[index - 1];
		}

		private static bool HasPose(JObject a) => a["position"] != null || a["look_at"] != null || a["forward"] != null || a["fov"] != null || a["roll"] != null || a["follow"] != null;

		/// <summary>The basis keyframe (or the current camera) with the given position / look_at / fov / roll / follow applied.</summary>
		private static ReSekaiReplayTimeline.CameraKeyframe PoseFrom(IReSekaiPlayer p, JObject a, ReSekaiReplayTimeline.CameraKeyframe basis)
		{
			ReSekaiFreeCamera cam = p.FreeCamera;
			Vector3 pos = basis?.Position ?? cam.Position;
			Quaternion rot = basis?.Rotation ?? cam.CurrentRotation;
			float fov = basis?.fov ?? cam.FieldOfView;
			float roll = basis?.roll ?? cam.Roll;
			int follow = basis?.lockOnCharIndex ?? cam.LockOnCharacterIndex;
			if (a["position"] != null) pos = ToVec(a["position"]);
			if (a["roll"] != null) roll = Mathf.Clamp((float)a["roll"], -45f, 45f);
			Vector3 euler = rot.eulerAngles;
			if (a["look_at"] != null || a["forward"] != null)
			{
				Vector3 dir = a["look_at"] != null ? ToVec(a["look_at"]) - pos : ToVec(a["forward"]);
				if (dir.sqrMagnitude < 1e-6f) throw new ArgumentException(a["look_at"] != null ? "look_at 和 position 重合" : "forward 不能是零向量");
				euler = Quaternion.LookRotation(dir.normalized, Vector3.up).eulerAngles;
				follow = -1;
			}
			rot = Quaternion.Euler(euler.x, euler.y, roll);
			if (a["fov"] != null) fov = Mathf.Clamp((float)a["fov"], 10f, 110f);
			if (a["follow"] != null)
			{
				int f = (int)a["follow"];
				if (f < 0 || f > p.CharacterCount) throw new ArgumentException($"follow 要在 0 到 {p.CharacterCount} 之间");
				follow = f - 1;
			}
			return new ReSekaiReplayTimeline.CameraKeyframe { Position = pos, Rotation = rot, fov = fov, roll = roll, lockOnCharIndex = follow };
		}

		private static JObject KeyframeList(IReSekaiPlayer p)
		{
			ReSekaiReplayTimeline tl = p.ReplayTimeline;
			var list = new JArray();
			for (int i = 0; i < tl.Keyframes.Count; i++)
			{
				var k = tl.Keyframes[i];
				int ease = (int)k.ease;
				list.Add(new JObject
				{
					["index"] = i + 1, ["time"] = Math.Round((k.timeMs - p.Clock.StartMs) / 1000.0, 3),
					["ease"] = ease >= 0 && ease < EaseNames.Length ? EaseNames[ease] : ease.ToString(),
					["position"] = Vec(k.Position, 3), ["forward"] = Vec(k.Rotation * Vector3.forward, 4),
					["fov"] = Math.Round(k.fov, 2), ["roll"] = Math.Round(k.roll, 2), ["follow"] = k.lockOnCharIndex + 1
				});
			}
			return new JObject
			{
				["keyframes"] = list, ["use_keyframes"] = tl.PathPlaybackEnabled, ["can_undo"] = tl.CanUndo, ["can_redo"] = tl.CanRedo,
				["schemes"] = new JArray(ReSekaiReplayTimeline.ListSchemes(p.ContentId).Cast<object>().ToArray())
			};
		}

		private IEnumerator EditKeyframes(Call c)
		{
			IReSekaiPlayer p = IdlePlayer();
			ReSekaiReplayTimeline tl = p.ReplayTimeline;
			JObject a = c.Args;
			string action = (string)a["action"] ?? "list";
			switch (action)
			{
				case "list":
					break;
				case "add":
				{
					long t = a["time"] != null ? Ms(p, a["time"]) : p.Clock.CurrentTimeMs;
					if (t < p.Clock.StartMs || t > p.Clock.EndMs) throw new ArgumentException($"time 超出{ReSekaiPlayerApp.Span}范围");
					var pose = PoseFrom(p, a, null);
					var k = tl.AddOrUpdateKeyframe(t, pose.Position, pose.Rotation, pose.fov, pose.roll, pose.lockOnCharIndex);
					if (a["ease"] != null) tl.SetEase(k, ParseEase(a["ease"]));
					break;
				}
				case "update":
				{
					var k = KeyAt(tl, a);
					if (HasPose(a))
					{
						var pose = PoseFrom(p, a, k);
						tl.AddOrUpdateKeyframe(k.timeMs, pose.Position, pose.Rotation, pose.fov, pose.roll, pose.lockOnCharIndex);
					}
					if (a["ease"] != null) tl.SetEase(k, ParseEase(a["ease"]));
					if (a["time"] != null)
					{
						long t = Ms(p, a["time"]);
						if (t < p.Clock.StartMs || t > p.Clock.EndMs) throw new ArgumentException($"time 超出{ReSekaiPlayerApp.Span}范围");
						if (t != k.timeMs && !tl.MoveKeyframe(k, t)) throw new ArgumentException("那一帧已经有关键帧");
					}
					break;
				}
				case "set": tl.ReplaceKeyframes(ParseKeyframeSet(p, a["keyframes"])); break;
				case "delete": tl.RemoveKeyframe(KeyAt(tl, a)); break;
				case "clear": tl.ClearKeyframes(); break;
				case "undo": if (!tl.Undo()) throw new InvalidOperationException("没有可以撤销的操作"); break;
				case "redo": if (!tl.Redo()) throw new InvalidOperationException("没有可以重做的操作"); break;
				case "save_scheme": tl.SaveScheme(p.ContentId, p.ContentTitle, SchemeName(a)); break;
				case "load_scheme":
					if (!ReSekaiReplayTimeline.ListSchemes(p.ContentId).Contains(SchemeName(a))) throw new FileNotFoundException("没有这个方案，见 list_schemes");
					tl.LoadScheme(p.ContentId, SchemeName(a));
					break;
				case "delete_scheme": ReSekaiReplayTimeline.DeleteScheme(p.ContentId, SchemeName(a)); break;
				case "list_schemes": break;
				default: throw new ArgumentException("action 不对，见 help");
			}
			if (a["use_keyframes"] != null) tl.PathPlaybackEnabled = (bool)a["use_keyframes"];
			if (action != "list" && action != "list_schemes" && action != "save_scheme" && action != "delete_scheme") p.SaveKeyframes();
			for (int i = 0; i < 2; i++) yield return null;
			c.Json(KeyframeList(p));
		}

		private static string SchemeName(JObject a)
		{
			string name = ReSekaiReplayTimeline.CleanSchemeName((string)a["name"]);
			if (name.Length == 0) throw new ArgumentException("需要 name（方案名）");
			return name;
		}

		/// <summary>The keyframes of a set call, checked and sorted. Fields as in list; fov, roll and follow default to 50, 0 and none.</summary>
		private static List<ReSekaiReplayTimeline.CameraKeyframe> ParseKeyframeSet(IReSekaiPlayer p, JToken token)
		{
			if (!(token is JArray items)) throw new ArgumentException("set 需要 keyframes 数组（每项格式同 list 的 keyframes）");
			var keys = new List<ReSekaiReplayTimeline.CameraKeyframe>();
			foreach (JToken item in items)
			{
				int n = keys.Count + 1;
				if (!(item is JObject k)) throw new ArgumentException($"第 {n} 个关键帧不是对象");
				if (k["time"] == null || k["position"] == null || (k["look_at"] == null && k["forward"] == null))
					throw new ArgumentException($"第 {n} 个关键帧要有 time、position，以及 look_at 或 forward");
				long t = Ms(p, k["time"]);
				if (t < p.Clock.StartMs || t > p.Clock.EndMs) throw new ArgumentException($"第 {n} 个关键帧的 time 超出{ReSekaiPlayerApp.Span}范围");
				var basis = new ReSekaiReplayTimeline.CameraKeyframe { Position = Vector3.zero, Rotation = Quaternion.identity, fov = 50f, roll = 0f, lockOnCharIndex = -1 };
				ReSekaiReplayTimeline.CameraKeyframe key;
				try
				{
					key = PoseFrom(p, k, basis);
				}
				catch (ArgumentException ex)
				{
					throw new ArgumentException($"第 {n} 个关键帧：{ex.Message}");
				}
				key.timeMs = t;
				key.ease = k["ease"] != null ? ParseEase(k["ease"]) : ReSekaiReplayTimeline.KeyEase.Smooth;
				keys.Add(key);
			}
			keys.Sort((x, y) => x.timeMs.CompareTo(y.timeMs));
			for (int i = 1; i < keys.Count; i++)
			{
				if (keys[i].timeMs - keys[i - 1].timeMs <= ReSekaiReplayTimeline.SameKeyframeMs)
					throw new ArgumentException($"{Sec(keys[i].timeMs - p.Clock.StartMs)} 秒附近有两个关键帧（间隔至少 0.01 秒）");
			}
			return keys;
		}

		private IEnumerator Screenshot(Call c)
		{
			IReSekaiPlayer p = ReadyPlayer();
			if (c.Args["time"] != null)
			{
				if (p.IsRecorderBusy) throw new InvalidOperationException("录制中不能跳转");
				p.SetPaused(true);
				yield return null;   // the frame under way still plays on
				p.Seek(Ms(p, c.Args["time"]));
				for (int i = 0; i < 5; i++) yield return null;
			}
			yield return null;
			yield return new WaitForEndOfFrame();

			int width = Mathf.Clamp((int?)c.Args["width"] ?? 960, 320, 1920);
			bool ui = (bool?)c.Args["ui"] ?? false;
			Texture source;
			Texture2D screen = null;
			if (ui)
			{
				screen = ScreenCapture.CaptureScreenshotAsTexture();
				source = screen;
			}
			else
			{
				if (guardPlayer != p)
				{
					renderGuard?.Dispose();
					renderGuard = new ReSekaiRenderGuard(p.MainCamera);
					guardPlayer = p;
				}
				renderGuard.EnsureRendered();
				source = p.RenderTexture;
				if (source == null) throw new InvalidOperationException("画面纹理丢失");
			}
			int height = Mathf.Max(2, Mathf.RoundToInt(width * (float)source.height / source.width));
			RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
			var picture = new Texture2D(width, height, TextureFormat.RGB24, false);
			byte[] jpg;
			try
			{
				if (ui)
				{
					Graphics.Blit(source, target);
				}
				else
				{
					// The recorder's pass, so the picture matches the video (including fades and supersampling).
					var material = new Material(Resources.Load<Shader>("resekai/capture"));
					ReSekaiRenderQuality.Configure(material, source, width, height, p.FrontView.VisibleFade, 0f, false);
					Graphics.Blit(source, target, material, 0);
					Destroy(material);
				}
				RenderTexture previous = RenderTexture.active;
				RenderTexture.active = target;
				picture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
				RenderTexture.active = previous;
				jpg = picture.EncodeToJPG(85);
			}
			finally
			{
				RenderTexture.ReleaseTemporary(target);
				Destroy(picture);
				if (screen != null) Destroy(screen);
			}

			Camera main = p.MainCamera;
			var people = new JArray();
			for (int i = 0; i < p.CharacterCount; i++)
			{
				Sekai.Core.CharacterModel ch = p.ModelToFollow(i);
				if (ch == null || !ch.gameObject.activeInHierarchy) continue;
				JObject person = DescribeCharacter(i, ch, main, width, height);
				if (!ReSekaiStageMap.IsShown(ch)) person["shown"] = false;
				people.Add(person);
			}
			c.Image(jpg);
			c.Json(new JObject
			{
				["time"] = Sec(p.Clock.CurrentTimeMs - p.Clock.StartMs), ["size"] = new JArray(width, height),
				["chapter"] = p.ReplayTimeline.GetChapterAt(p.Clock.CurrentTimeMs)?.label, ["camera"] = CameraState(p), ["characters"] = people
			});
		}

		private IEnumerator VR(Call c)
		{
			IReSekaiPlayer p = ReadyPlayer();
			ReSekaiVR vr = p is Component owner ? owner.GetComponent<ReSekaiVR>() : null;
			if (vr == null) throw new InvalidOperationException("这里没有 VR（Windows 版和 Quest 上才有）");
			JObject a = c.Args;
			if (a["scale"] != null) vr.ScaleIndex = (int)a["scale"];
			if (a["smooth_turn"] != null) vr.SmoothTurn = (bool)a["smooth_turn"];
			if (a["show"] is JObject show)
			{
				foreach (JProperty part in show.Properties())
				{
					int k = Array.IndexOf(ReSekaiVRLayers.Keys, part.Name);
					if (k < 0) throw new ArgumentException("show 里没有 " + part.Name);
					vr.Layers.SetShown(ReSekaiVRLayers.Order[k], (bool)part.Value);
				}
			}
			if (a["mode"] != null)
			{
				string wanted = (string)a["mode"];
				vr.SetMode(wanted == "off" ? ReSekaiVRMode.Off : wanted == "preview" ? ReSekaiVRMode.Preview
					: wanted == "steamvr" ? ReSekaiVRMode.SteamVR : wanted == "headset" ? ReSekaiVRMode.Headset : throw new ArgumentException("mode 不对"));
				if (vr.Mode == ReSekaiVRMode.Off && wanted != "off") throw new InvalidOperationException(vr.StatusText ?? "开不了 VR");
			}
			float until = Time.realtimeSinceStartup + Mathf.Clamp((float?)a["wait"] ?? 0f, 0f, 30f);
			while (vr.Mode >= ReSekaiVRMode.SteamVR && !vr.IsRendering && Time.realtimeSinceStartup < until) yield return null;
			// The first frames put the head at the spot.
			for (int i = 0; i < 3; i++) yield return null;
			if (vr.IsRendering)
			{
				switch ((string)a["action"])
				{
					case null: break;
					case "next_spot": vr.NextSpot(1); break;
					case "prev_spot": vr.NextSpot(-1); break;
					case "recenter": vr.Recenter(); break;
					case "turn_left": vr.Turn(-30f); break;
					case "turn_right": vr.Turn(30f); break;
					default: throw new ArgumentException("action 不对");
				}
				if (a["move"] is JArray move && move.Count == 3) vr.Move(new Vector3((float)move[0], (float)move[1], (float)move[2]));
				if (a["look"] is JArray look && look.Count == 2) vr.Look((float)look[0], vr.PreviewPitch + (float)look[1]);
				for (int i = 0; i < 3; i++) yield return null;
			}
			if (((bool?)a["snapshot"] ?? false) && vr.Mirror != null)
			{
				yield return new WaitForEndOfFrame();
				byte[] jpg = vr.MirrorJpg((int?)a["width"] ?? 1280);
				if (jpg != null) c.Image(jpg);
			}
			JObject reply = vr.StatusJson();
			reply["show"] = VRLayerState(vr.Layers, false);
			reply["renderers"] = VRLayerState(vr.Layers, true);
			c.Json(reply);
		}

		/// <summary>Each part: shown or not, or how many renderers it had at the last look (only looked at while one is off).</summary>
		private static JObject VRLayerState(ReSekaiVRLayers layers, bool counts)
		{
			var o = new JObject();
			for (int i = 0; i < ReSekaiVRLayers.Keys.Length; i++)
			{
				ReSekaiVRLayer layer = ReSekaiVRLayers.Order[i];
				o[ReSekaiVRLayers.Keys[i]] = counts ? (JToken)layers.CountOf(layer) : layers.IsShown(layer);
			}
			return o;
		}

		// Three frames each: 0.05–0.3 s depending on the picture settings, so 200 stay well inside the call timeout.
		private const int MaxSamples = 200;

		/// <summary>Positions without pictures: seek, let the animation settle for three frames, read the joints.</summary>
		private IEnumerator Characters(Call c)
		{
			IReSekaiPlayer p = ReadyPlayer();
			JObject a = c.Args;
			var times = new List<double>();
			if (a["times"] is JArray list)
			{
				foreach (JToken t in list) times.Add((double)t);
			}
			else if (a["start"] != null || a["end"] != null)
			{
				if (a["start"] == null || a["end"] == null) throw new ArgumentException("start 和 end 要一起给");
				double start = (double)a["start"], end = (double)a["end"], step = (double?)a["step"] ?? 0.5;
				if (step < 1.0 / 60.0) throw new ArgumentException("step 至少 1/60 秒");
				if (end < start) throw new ArgumentException("end 要大于 start");
				for (int i = 0; start + i * step <= end + 1e-6 && times.Count <= MaxSamples; i++) times.Add(Math.Round(start + i * step, 4));
			}
			else if (a["time"] != null)
			{
				times.Add((double)a["time"]);
			}
			if (times.Count > MaxSamples) throw new ArgumentException($"一次最多 {MaxSamples} 个时刻，分几次取");
			int width = Mathf.Clamp((int?)a["width"] ?? 960, 64, 7680);
			Vector2Int size = p.CurrentOutputSize;
			int height = Mathf.Max(2, Mathf.RoundToInt(width * (float)size.y / Mathf.Max(1, size.x)));
			var samples = new JArray();
			if (times.Count == 0)
			{
				samples.Add(Sample(p, width, height));
			}
			else
			{
				if (p.IsRecorderBusy) throw new InvalidOperationException("录制中不能跳转");
				long backMs = p.Clock.CurrentTimeMs;
				bool wasPaused = p.Clock.IsPaused;
				p.SetPaused(true);
				yield return null;
				foreach (double t in times)
				{
					p.Seek(Ms(p, t));
					for (int i = 0; i < 3; i++) yield return null;
					if (c.Abandoned) yield break;
					samples.Add(Sample(p, width, height));
				}
				// Leave the playhead where it was.
				p.Seek(backMs);
				p.SetPaused(wasPaused);
				yield return null;
			}
			c.Json(new JObject { ["count"] = samples.Count, ["size"] = new JArray(width, height), ["samples"] = samples });
		}

		private static JObject Sample(IReSekaiPlayer p, int width, int height)
		{
			Camera main = p.MainCamera;
			var people = new JArray();
			for (int i = 0; i < p.CharacterCount; i++)
			{
				Sekai.Core.CharacterModel ch = p.ModelToFollow(i);
				if (ch == null || !ch.gameObject.activeInHierarchy) continue;
				JObject person = DescribeCharacter(i, ch, main, width, height);
				if (!ReSekaiStageMap.IsShown(ch)) person["shown"] = false;
				people.Add(person);
			}
			return new JObject
			{
				["time"] = Math.Round((p.Clock.CurrentTimeMs - p.Clock.StartMs) / 1000.0, 3),
				["chapter"] = p.ReplayTimeline.GetChapterAt(p.Clock.CurrentTimeMs)?.label,
				["camera"] = new JObject { ["position"] = Vec(main.transform.position), ["forward"] = Vec(main.transform.forward, 3), ["fov"] = Math.Round(main.fieldOfView, 1) },
				["characters"] = people
			};
		}

		private IEnumerator SaveScreenshot(Call c)
		{
			IReSekaiPlayer p = IdlePlayer();
			ReSekaiScreenshot.Options options = p.Screenshot.Chosen();
			if (c.Args["format"] != null)
			{
				string format = (string)c.Args["format"];
				if (format != "png" && format != "jpg") throw new ArgumentException("format 只能是 png、jpg");
				options.Format = format == "png" ? ReSekaiScreenshot.ImageFormat.Png : ReSekaiScreenshot.ImageFormat.Jpg;
			}
			options.Png16 = (bool?)c.Args["png16"] ?? options.Png16;
			if (c.Args["height"] != null)
			{
				int height = (int)c.Args["height"];
				if (!new[] { 720, 1080, 1440, 2160, 2880, 4320 }.Contains(height)) throw new ArgumentException("height 只能是 720、1080、1440、2160、2880、4320");
				options.Height = height;
				options.Width = height * 16 / 9;
			}
			if (c.Args["quality"] is JObject qa)
			{
				options.Quality = options.Quality.Clone();
				ReadQuality(options.Quality, qa, true);
			}
			if (c.Args["time"] != null)
			{
				p.SetPaused(true);
				yield return null;   // the frame under way still plays on
				p.Seek(Ms(p, c.Args["time"]));
				for (int i = 0; i < 5; i++) yield return null;
			}
			ReSekaiScreenshot.Still still = p.Screenshot.Take(options);
			while (!still.Done) yield return null;
			if (still.Error != null) throw new InvalidOperationException("截屏失败：" + still.Error.Message);
			c.Json(new JObject
			{
				["path"] = still.SavedPath, ["size"] = new JArray(options.Width, options.Height), ["bits"] = still.Deep ? 16 : 8,
				["quality"] = ReSekaiRenderQuality.Fit(options.Quality, options.Width, options.Height).Summary()
			});
			c.Text("已保存：" + still.SavedPath);
		}

		private IEnumerator Record(Call c)
		{
			IReSekaiPlayer p = ReadyPlayer();
			ReSekaiOfflineRecorder rec = p.Recorder;
			if ((string)c.Args["action"] == "cancel")
			{
				if (!rec.IsBusy) throw new InvalidOperationException("没有在录制");
				rec.Cancel();
				c.Text("正在停止。已渲染的部分会保留，除非编码器 10 秒内收不完尾。");
				yield break;
			}
			if (rec.IsBusy) throw new InvalidOperationException("已经在录制");
			if (c.Args["start"] == null || c.Args["end"] == null) throw new ArgumentException("需要 start 和 end（秒）");
			long startMs = Math.Max(p.Clock.StartMs, Ms(p, c.Args["start"]));
			long endMs = Math.Min(p.Clock.EndMs, Ms(p, c.Args["end"]));
			if (endMs - startMs < 100L) throw new ArgumentException($"范围太短或超出{ReSekaiPlayerApp.Span}");

			string format = (string)c.Args["format"] ?? "mp4";
			if (format != "mp4" && format != "jpg" && format != "png") throw new ArgumentException("format 只能是 mp4、jpg、png");
			string panoramaKey = (string)c.Args["panorama"] ?? "none";
			int kindIndex = Array.IndexOf(ReSekaiPanorama.Keys, panoramaKey);
			if (kindIndex < 0) throw new ArgumentException("panorama 只能是 " + string.Join("、", ReSekaiPanorama.Keys));
			ReSekaiPanoramaKind panorama = ReSekaiPanorama.Kinds[kindIndex];
			int width;
			int height;
			if (panorama != ReSekaiPanoramaKind.None)
			{
				Vector2Int[] sizes = ReSekaiPanorama.Sizes(panorama);
				height = (int?)c.Args["height"] ?? sizes[0].y;
				Vector2Int match = sizes.FirstOrDefault(sz => sz.y == height);
				if (match == Vector2Int.zero) throw new ArgumentException($"{panoramaKey} 全景的 height 只能是 {string.Join("、", sizes.Select(sz => sz.y))}");
				width = match.x;
			}
			else
			{
				height = (int?)c.Args["height"] ?? 1080;
				int[] heights = format == "mp4" ? new[] { 720, 1080, 1440, 2160, 2880, 4320 } : new[] { 360, 540, 720, 1080, 1440, 2160, 2880, 4320 };
				if (!heights.Contains(height)) throw new ArgumentException($"{format} 的 height 只能是 {string.Join("、", heights)}");
				width = height * 16 / 9;
			}
			float ipdCm = (float?)c.Args["ipd"] ?? ReSekaiPanorama.DefaultIpd * 100f;
			if (ipdCm < 0f || ipdCm > 30f) throw new ArgumentException("ipd 是厘米，0–30");
			string outputDir = (string)c.Args["output_dir"];
			if (!string.IsNullOrWhiteSpace(outputDir))
			{
				outputDir = outputDir.Trim().Trim('"');
				if (!Path.IsPathRooted(outputDir)) throw new ArgumentException("output_dir 要写完整路径，例如 E:\\Renders");
				try
				{
					Directory.CreateDirectory(outputDir);
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
				{
					throw new ArgumentException($"output_dir 用不了：{ex.Message}");
				}
			}
			int fps = (int?)c.Args["fps"] ?? 60;
			if (fps != 30 && fps != 60) throw new ArgumentException("fps 只能是 30 或 60");
			rec.Mode = format == "jpg" ? ReSekaiOfflineRecorder.OutputMode.JpgSequence
				: format == "png" ? ReSekaiOfflineRecorder.OutputMode.PngSequence : ReSekaiOfflineRecorder.OutputMode.Video;
			rec.Height = height;
			rec.Width = width;
			rec.Panorama = panorama;
			rec.Ipd = ipdCm / 100f;
			rec.Fps = fps;
			rec.IncludeAudio = (bool?)c.Args["audio"] ?? true;
			if (rec.Mode == ReSekaiOfflineRecorder.OutputMode.Video && !rec.CanEncodeVideo) throw new InvalidOperationException(rec.VideoUnavailableReason);
			long bytes = rec.EstimateBytes(startMs, endMs);
			long free = ReSekaiOfflineRecorder.FreeBytes();
			if (free >= 0L && bytes > free - (1L << 30)) throw new InvalidOperationException("空间不足（会预留 1 GB）");

			ReSekaiQualityProfile quality = ReSekaiRenderQuality.Record.Clone();
			if (c.Args["quality"] is JObject qa) ReadQuality(quality, qa, true);
			string encoderProblem = rec.Mode == ReSekaiOfflineRecorder.OutputMode.Video
				? ReSekaiOfflineRecorder.EncoderUnavailableReason(quality) ?? ReSekaiOfflineRecorder.PanoramaUnavailableReason(panorama, quality) : null;
			if (encoderProblem != null) throw new InvalidOperationException(encoderProblem);
			rec.StartRender(startMs, endMs, (bool?)c.Args["use_keyframes"] ?? false, quality, outputDir, (int?)c.Args["jitter"] ?? 0);
			if (!rec.IsBusy) throw new InvalidOperationException(rec.LastResult);
			ReSekaiQualityProfile fitted = rec.Quality;
			float scale = fitted.superSample;
			int renderWidth = Mathf.RoundToInt(rec.Width * scale), renderHeight = Mathf.RoundToInt(rec.Height * scale);
			if (panorama != ReSekaiPanoramaKind.None)
			{
				Vector2Int view = rec.PanoramaViewSize(quality);
				renderWidth = view.x;
				renderHeight = view.y;
			}
			c.Json(new JObject
			{
				["started"] = true, ["format"] = format, ["frames"] = rec.CountFrames(startMs, endMs), ["fps"] = rec.Fps,
				["output_size"] = new JArray(rec.Width, rec.Height), ["render_size"] = new JArray(renderWidth, renderHeight),
				["quality"] = fitted.Summary(), ["audio"] = rec.IncludeAudio,
				["panorama"] = panoramaKey, ["renders_per_frame"] = ReSekaiPanorama.RenderCount(panorama, rec.Width, rec.Height),
				["output_dir"] = string.IsNullOrWhiteSpace(outputDir) ? ReSekaiOfflineRecorder.OutputRoot : outputDir
			});
			c.Text($"已开始：{rec.Width}×{rec.Height} {rec.Fps} 帧，共 {rec.CountFrames(startMs, endMs)} 帧，按 {renderWidth}×{renderHeight} 渲染"
				+ (rec.IncludeAudio ? "，先实时播放一遍录声音" : string.Empty) + "。用 status 看 recorder 的 progress、last_result、last_output。");
		}

		private static readonly string[] PresetNames = { "original", "high", "best", "extreme" };

		/// <summary>
		/// Plays for a few seconds and reports what the frames cost: whole frame, the main and render threads and the GPU
		/// (FrameTimingManager, on with Frame Timing Stats), and the draw counts (release players have the Render counters).
		/// </summary>
		private IEnumerator Perf(Call c)
		{
			IReSekaiPlayer p = ReadyPlayer();
			if (p.IsRecorderBusy) throw new InvalidOperationException("录制中不能测");
			float seconds = Mathf.Clamp((float?)c.Args["seconds"] ?? 5f, 1f, 30f);
			bool uncapped = (bool?)c.Args["uncapped"] == true;
			bool wasPaused = p.Clock.IsPaused;
			if (c.Args["from"] != null)
			{
				p.SetPaused(true);
				p.Seek(Ms(p, c.Args["from"]));
				for (int i = 0; i < 10; i++) yield return null;
			}
			int savedHeight = p.DisplayHeight;
			bool qualityChanged = false;
			if (c.Args["quality"] is JObject perfQuality)
			{
				ReSekaiQualityProfile trial = ReSekaiRenderQuality.Preview.Clone();
				ReadQuality(trial, perfQuality, false);
				p.ApplyQuality(trial);
				qualityChanged = true;
			}
			if (c.Args["display_height"] != null) p.DisplayHeight = (int)c.Args["display_height"];
			p.SetPaused(false);
			int savedRate = Application.targetFrameRate;
			if (uncapped) Application.targetFrameRate = -1;
			// Let the seek, the first loads and the frame rate settle.
			for (int i = 0; i < 30; i++) yield return null;
			var disabled = new List<MonoBehaviour>();
			if (c.Args["disable"] is JArray disableTypes && disableTypes.Count > 0)
			{
				var typeNames = new HashSet<string>(disableTypes.Select(t => (string)t));
				foreach (MonoBehaviour behaviour in FindObjectsOfType<MonoBehaviour>())
				{
					if (behaviour.enabled && typeNames.Contains(behaviour.GetType().Name))
					{
						behaviour.enabled = false;
						disabled.Add(behaviour);
					}
				}
				for (int i = 0; i < 10; i++) yield return null;
			}
			var frame = new List<double>();
			var main = new List<double>();
			var render = new List<double>();
			var gpu = new List<double>();
			var wait = new List<double>();
			var draws = new List<double>();
			var setPass = new List<double>();
			var triangles = new List<double>();
			var gc = new List<double>();
			var timings = new FrameTiming[1];
			using (var drawRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count"))
			using (var passRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "SetPass Calls Count"))
			using (var triRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Triangles Count"))
			using (var gcRec = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame"))
			{
				ReSekaiLoopTimer.Begin();
				yield return null;
				float end = Time.realtimeSinceStartup + seconds;
				while (Time.realtimeSinceStartup < end && !p.Clock.IsPaused)
				{
					yield return null;
					frame.Add(Time.unscaledDeltaTime * 1000.0);
					FrameTimingManager.CaptureFrameTimings();
					if (FrameTimingManager.GetLatestTimings(1, timings) > 0)
					{
						main.Add(timings[0].cpuMainThreadFrameTime);
						render.Add(timings[0].cpuRenderThreadFrameTime);
						gpu.Add(timings[0].gpuFrameTime);
						wait.Add(timings[0].cpuMainThreadPresentWaitTime);
					}
					if (drawRec.Valid) draws.Add(drawRec.LastValue);
					if (passRec.Valid) setPass.Add(passRec.LastValue);
					if (triRec.Valid) triangles.Add(triRec.LastValue);
					if (gcRec.Valid) gc.Add(gcRec.LastValue / 1024.0);
				}
			}
			List<KeyValuePair<string, double>> loop = ReSekaiLoopTimer.End();
			foreach (MonoBehaviour behaviour in disabled)
			{
				if (behaviour != null) behaviour.enabled = true;
			}
			var behaviours = new JArray();
			foreach (var group in FindObjectsOfType<MonoBehaviour>().Where(b => b.enabled).GroupBy(b => b.GetType())
				.Select(g => new { Type = g.Key, Count = g.Count(), Magic = PerFrameMethods(g.Key) }).Where(g => g.Magic.Length > 0)
				.OrderByDescending(g => g.Count).Take(40))
			{
				behaviours.Add($"{group.Type.Name} ×{group.Count} {group.Magic}");
			}
			var cameras = new JArray();
			foreach (Camera cam in Camera.allCameras)
			{
				cameras.Add($"{cam.name} depth {cam.depth} {(cam.targetTexture != null ? "→ texture" : "→ screen")}");
			}
			if (uncapped) Application.targetFrameRate = savedRate;
			long at = p.Clock.CurrentTimeMs;
			Vector2Int measuredRender = p.RenderSize, measuredOutput = p.CurrentOutputSize;
			string measuredQuality = p.ActiveQuality?.Summary();
			if (c.Args["display_height"] != null) p.DisplayHeight = savedHeight;
			if (qualityChanged) p.ApplyQuality(ReSekaiRenderQuality.Preview);
			var steps = new JArray();
			double loopTotal = loop.Sum(x => x.Value);
			foreach (KeyValuePair<string, double> step in loop.Take(16))
			{
				steps.Add(new JArray(step.Key, Math.Round(step.Value, 2)));
			}
			if (wasPaused) p.SetPaused(true);
			JObject Stats(List<double> v)
			{
				if (v.Count == 0) return null;
				var sorted = v.OrderBy(x => x).ToList();
				return new JObject
				{
					["avg"] = Math.Round(v.Average(), 2), ["p50"] = Math.Round(sorted[sorted.Count / 2], 2),
					["p95"] = Math.Round(sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.95))], 2), ["max"] = Math.Round(sorted[sorted.Count - 1], 2)
				};
			}
			c.Json(new JObject
			{
				["frames"] = frame.Count, ["fps"] = frame.Count > 0 ? Math.Round(1000.0 / frame.Average(), 1) : 0, ["uncapped"] = uncapped, ["until"] = Sec(at - p.Clock.StartMs),
				["frame_ms"] = Stats(frame), ["main_ms"] = Stats(main), ["render_thread_ms"] = Stats(render), ["gpu_ms"] = Stats(gpu), ["present_wait_ms"] = Stats(wait),
				["loop_ms"] = Math.Round(loopTotal, 2), ["loop_steps"] = steps, ["disabled"] = disabled.Count,
				["behaviours"] = behaviours, ["cameras"] = cameras,
				["draw_calls"] = Stats(draws), ["setpass_calls"] = Stats(setPass), ["triangles"] = Stats(triangles), ["gc_kb_per_frame"] = Stats(gc),
				["screen"] = new JArray(Screen.width, Screen.height), ["output_size"] = new JArray(measuredOutput.x, measuredOutput.y),
				["render_size"] = new JArray(measuredRender.x, measuredRender.y), ["quality"] = measuredQuality, ["characters"] = p.CharacterCount,
				["device"] = $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), {SystemInfo.processorType}"
			});
		}

		private static readonly Dictionary<Type, string> perFrameMethods = new Dictionary<Type, string>();

		/// <summary>Which of Update / LateUpdate / FixedUpdate a script type has (Unity calls them every frame), as "U L F".</summary>
		private static string PerFrameMethods(Type type)
		{
			if (perFrameMethods.TryGetValue(type, out string found)) return found;
			const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
				| System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
			var marks = new List<string>();
			foreach (var (method, mark) in new[] { ("Update", "U"), ("LateUpdate", "L"), ("FixedUpdate", "F") })
			{
				for (Type t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
				{
					if (t.GetMethod(method, flags, null, Type.EmptyTypes, null) != null)
					{
						marks.Add(mark);
						break;
					}
				}
			}
			return perFrameMethods[type] = string.Join(" ", marks);
		}

		private IEnumerator SpatialAudio(Call c)
		{
			if (c.Args["mode"] != null || c.Args["head_tracking"] != null)
			{
				if (!ReSekaiSpatialAudio.Supported) throw new InvalidOperationException("这个平台没有空间音频（只在 macOS）");
				ReSekaiSpatialAudio.Mode mode = ReSekaiSpatialAudio.Current;
				if (c.Args["mode"] != null)
				{
					int index = Array.IndexOf(ReSekaiSpatialAudio.Keys, (string)c.Args["mode"]);
					if (index < 0) throw new ArgumentException("mode 只能是 off、front、camera");
					mode = (ReSekaiSpatialAudio.Mode)index;
				}
				bool head = c.Args["head_tracking"] != null ? (bool)c.Args["head_tracking"] : ReSekaiSpatialAudio.HeadTracking;
				ReSekaiSpatialAudio.Set(mode, head, false);
			}
			c.Json(ReSekaiSpatialAudio.Describe());
			yield break;
		}

		private IEnumerator Quality(Call c)
		{
			string target = (string)c.Args["target"] ?? "preview";
			if (target != "preview" && target != "record") throw new ArgumentException("target 只能是 preview 或 record");
			bool forRecording = target == "record";
			ReSekaiQualityProfile q = forRecording ? ReSekaiRenderQuality.Record : ReSekaiRenderQuality.Preview;
			if (ReadQuality(q, c.Args, forRecording))
			{
				ReSekaiRenderQuality.Save();
				IReSekaiPlayer p = Player();
				if (!forRecording && p != null && p.Phase == ReSekaiPlayerPhase.Ready && !p.IsRecorderBusy) p.ApplyQuality(ReSekaiRenderQuality.Preview);
			}
			c.Json(new JObject
			{
				["preview"] = JObject.Parse(JsonUtility.ToJson(ReSekaiRenderQuality.Preview)), ["preview_summary"] = ReSekaiRenderQuality.Preview.Summary(),
				["record"] = JObject.Parse(JsonUtility.ToJson(ReSekaiRenderQuality.Record)), ["record_summary"] = ReSekaiRenderQuality.Record.Summary(),
				["max_texture_size"] = SystemInfo.maxTextureSize, ["h265"] = ReSekaiRenderQuality.CanUseH265,
				["h265_gpu"] = ReSekaiRenderQuality.CanUseGpuEncoder is bool gpu ? (JToken)gpu : "checking"
			});
			yield break;
		}

		/// <summary>Applies the quality fields that are present. Returns whether anything changed.</summary>
		private static bool ReadQuality(ReSekaiQualityProfile q, JObject a, bool forRecording)
		{
			bool changed = false;
			if (a["preset"] != null)
			{
				int index = Array.IndexOf(PresetNames, (string)a["preset"]);
				if (index < 0) throw new ArgumentException("preset 只能是 original、high、best、extreme");
				int frameRate = q.frameRate, hdr = q.hdr, hdrPeak = q.hdrPeak;
				bool hdrDisplay = q.hdrDisplay;
				float hdrBloom = q.hdrBloom;
				string encoderArgs = q.encoderArgs;
				JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(ReSekaiRenderQuality.Preset(index, forRecording)), q);
				q.hdrBloom = hdrBloom;
				q.encoderArgs = encoderArgs;
				q.frameRate = frameRate;
				q.hdrDisplay = hdrDisplay;
				q.hdr = hdr;
				q.hdrPeak = hdrPeak;
				changed = true;
			}
			if (a["super_sample"] != null) { q.superSample = Mathf.Clamp((float)a["super_sample"], 1f, 4f); changed = true; }
			if (a["smaa"] != null) { q.smaa = (bool)a["smaa"]; changed = true; }
			if (a["aniso"] != null) { q.aniso = Mathf.Clamp((int)a["aniso"], 0, 16); changed = true; }
			if (a["lod_bias"] != null) { q.lodBias = Mathf.Clamp((float)a["lod_bias"], 0.1f, 16f); changed = true; }
			if (a["bloom"] != null) { q.bloom = Mathf.Clamp((float)a["bloom"], 0f, 4f); changed = true; }
			if (a["dither"] != null) { q.dither = (bool)a["dither"]; changed = true; }
			if (a["monitor"] != null) { q.monitor = Mathf.Clamp((int)a["monitor"], 0, 3); changed = true; }
			if (a["frame_rate"] != null && !forRecording)
			{
				int rate = (int)a["frame_rate"];
				if (rate == 60) rate = 0;
				if (!ReSekaiClock.FrameRateChoices().Contains(rate)) throw new ArgumentException("frame_rate 只能是 " + string.Join("、", ReSekaiClock.FrameRateChoices().Select(r => r == 0 ? 60 : r)));
				q.frameRate = rate;
				changed = true;
			}
			if (!ReSekaiPlayerApp.HasHdr && ((a["hdr"] != null && (int)a["hdr"] > 0) || (a["hdr_display"] != null && (bool)a["hdr_display"]))) throw new ArgumentException("这个应用的画面没有 HDR");
			if (a["hdr"] != null && forRecording) { q.hdr = Mathf.Clamp((int)a["hdr"], 0, 3); changed = true; }
			if (a["hdr_peak"] != null) { q.hdrPeak = Mathf.Clamp((int)a["hdr_peak"], 250, 1000); changed = true; }
			if (a["hdr_display"] != null && !forRecording) { q.hdrDisplay = (bool)a["hdr_display"]; changed = true; }
			if (a["hdr_bloom"] != null) { q.hdrBloom = Mathf.Clamp((float)a["hdr_bloom"], 0f, 2f); changed = true; }
			if (a["codec"] != null)
			{
				string codec = (string)a["codec"];
				int index = Array.IndexOf(new[] { "h264", "h265", "h265_gpu" }, codec);
				if (index < 0) throw new ArgumentException("codec 只能是 h264、h265 或 h265_gpu");
				q.codec = index;
				changed = true;
			}
			if (a["crf"] != null) { q.crf = Mathf.Clamp((int)a["crf"], 0, 51); changed = true; }
			if (a["ten_bit"] != null) { q.tenBit = (bool)a["ten_bit"]; changed = true; }
			if (a["chroma444"] != null) { q.chroma444 = (bool)a["chroma444"]; changed = true; }
			if (a["encoder_preset"] != null)
			{
				int index = Array.IndexOf(ReSekaiRenderQuality.EncoderPresets, (string)a["encoder_preset"]);
				if (index < 0) throw new ArgumentException("encoder_preset 只能是 fast、medium、slow、veryslow");
				q.encoderPreset = index;
				changed = true;
			}
			if (a["png16"] != null) { q.png16 = (bool)a["png16"]; changed = true; }
			if (a["encoder_args"] != null && forRecording)
			{
				string args = ((string)a["encoder_args"] ?? string.Empty).Trim();
				string problem = ReSekaiEncoderArgs.Problem(args);
				if (problem != null) throw new ArgumentException(problem);
				q.encoderArgs = args;
				changed = true;
			}
			return changed;
		}
	}
}
