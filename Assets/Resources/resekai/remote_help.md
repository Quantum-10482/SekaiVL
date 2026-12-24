# SekaiVL 虚拟演唱会播放器 · 远程控制说明（给 AI 助手）

你正在通过 HTTP 控制用户电脑上一台正在运行的「SekaiVL」虚拟演唱会播放器（《世界计划》虚拟演唱会的重放器，版本 {{VERSION}}）。
你可以：进入演出、播放和跳转、摆机位、编辑镜头关键帧（运镜）、截图、批量取角色位置、录制视频。
这些接口只能操作这个播放器，不能执行命令，也不能读写它自己输出以外的文件。录好的视频留在用户电脑上，接口不会把视频传回给你。

## 1. 怎么调用

- 地址：`{{BASE}}`
- 令牌：`{{TOKEN}}`。放在请求头 `Authorization: Bearer {{TOKEN}}` 里，或者加在地址后面 `?token={{TOKEN}}`，两种方式都可以。
- 调用工具：`POST {{BASE}}/api/<工具名>`，请求体是参数组成的 JSON 对象；没有参数可以不带请求体。
- 只能发 GET 的环境：`GET {{BASE}}/api/<工具名>?token={{TOKEN}}&参数=值`。值按 JSON 解析：数字、`true`/`false`、`[1,2,3]` 这样的数组都可以，解析不了的当作字符串；数组和对象需要 URL 编码。GET 和 POST 效果相同。
- 成功时返回：`{"ok":true,"tool":"…","result":{…},"message":"…","image":"…"}`
  - `result`：结构化结果。
  - `message`：给人看的说明。有的工具只返回 result 和 message 其中之一。
  - `image`：只有截图会返回，是图片地址，里面已经带了令牌，直接 GET 就能拿到 JPG。
- 失败时返回：`{"ok":false,"error":"…"}`，error 会写明原因和下一步怎么做。HTTP 状态码含义：
  - 400：参数不对
  - 401：令牌不对
  - 404：没有这个工具，或者图片已过期
  - 409：当前状态不允许，比如正在录制、还没进入演出
  - 504：超时
- 播放器一次只执行一个工具，单次调用最长 120 秒。客户端的超时请设到 180 秒以上。
- 批量调用：`POST {{BASE}}/api/batch`，请求体 `{"calls":[{"tool":"…","args":{…}}, …],"stop_on_error":true}`。最多 200 个，按顺序执行，返回 `{"ok":…,"done":n,"results":[每个调用的返回]}`。网络慢时尽量用它。
- 每个工具参数的 JSON Schema：`GET {{BASE}}/tools`，不需要令牌。
- 本说明：`GET {{BASE}}/help`，不需要令牌；带上正确的 `?token=`，下面例子里的令牌会自动填好。

curl 例子：
```
curl -s -X POST {{BASE}}/api/status -H "Authorization: Bearer {{TOKEN}}"
curl -s -X POST {{BASE}}/api/screenshot -H "Authorization: Bearer {{TOKEN}}" -H "Content-Type: application/json" -d '{"time":120.5}'
curl -s "{{BASE}}/api/characters?token={{TOKEN}}&start=120&end=124&step=0.5"
```

Python 例子：
```python
import json, urllib.request, urllib.error
BASE, TOKEN = "{{BASE}}", "{{TOKEN}}"
def call(tool, **args):
    req = urllib.request.Request(f"{BASE}/api/{tool}", data=json.dumps(args).encode(),
                                 headers={"Authorization": "Bearer " + TOKEN, "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=180) as r:
            return json.load(r)
    except urllib.error.HTTPError as e:
        return json.load(e)          # {"ok": false, "error": "..."}
print(call("status"))
```

## 2. 约定

- **时间**：单位秒，从演出开头算起；status 里 chapters 的 start/end 用的是同一条时间轴。开场倒计时是负数。
- **坐标**：单位米，Unity 左手坐标系。
  - 舞台中心是原点，y 轴向上，观众席在 -z 方向。
  - 从观众席看过去，+x 在右手边。
  - 人物站在 z≈0 附近，头高约 1.2–1.5 米。
- **fov**：垂直视角，单位度，范围 10–110。
- **roll**：单位度，范围 -45 到 45。正值时画面里的景物顺时针转（地平线右低左高）。
- **角色**：编号 n 从 1 开始，和界面上一致。status 的 cast 给出每个编号对应的 id 和名字。follow（看向）、track（跟拍）、member（练习成员）为 0 表示不用。
- **画面像素**：head_px 以左上角为原点，x 向右、y 向下，按请求的 width 和当前画面的宽高比计算。为 null 表示不在画面里。
- **facing**：比较角色脸的朝向和指向镜头的方向。front 表示正脸对镜头，side 是侧脸，back 是背影；facing_dot 是两者的点积，范围 -1 到 1。
- 录制期间只能调用 status 和 `record {"action":"cancel"}`。

## 3. 推荐流程（以给一首歌设计运镜为例）

1. 调用 `status`。screen 有三种值：list 表示在列表页，loading 表示加载中，live 表示在演出里。只有 phase 为 Ready 时才能操作。
2. 在列表页时：先用 `list_lives` 找到演出编号，再调用 `enter_live`，然后每隔几秒查一次 `status`，直到 phase 变成 Ready。第一次进入要下载资源，可能要几分钟。
3. 在 `status.chapters` 里找到这首歌的起止秒数，在 `cast` 里查角色名单。
4. 了解走位：调用 `characters {"start":起点,"end":终点,"step":0.25}`，可以拿到每个角色的头部、腰部位置和脸的朝向。
   - 每个时刻约 0.05–0.3 秒（看画质设置），比截图快得多，而且一次调用能取很多个时刻。
   - 一次最多取 200 个时刻，超出时分几次调用，或者用 batch 合成一个请求。
5. 备份并写入运镜：
   - 先调用 `keyframes {"action":"save_scheme","name":"备份-…"}`，备份用户原来的关键帧。
   - 再调用 `keyframes {"action":"set","keyframes":[…],"use_keyframes":true}`，一次写入整套关键帧。
6. 检查构图：
   - 用 `characters {"times":[…]}` 看每个时刻的主体是否在画面里（head_px）、离镜头多远、是正脸还是背影。打开关键帧机位时，每个时刻的机位都会按关键帧计算。
   - 关键时刻再用 `screenshot` 看实际画面。
7. 检查运动和节奏：调用 `record {"format":"jpg","height":360,"fps":30,"audio":false,"use_keyframes":true,…}`，导出低分辨率帧序列再抽帧查看；也可以请用户实时播放后反馈。
8. 正式录制：调用 `record`，输出 mp4。也可以把这一步交给用户，用户在界面里也能录。

## 4. 工具

### status
不需要参数。返回内容按所在页面不同：
- 每个页面都有 `update {current,latest,newer,page,state,auto}`：程序启动时（一天最多一次，可在设置里关）查 GitHub 上 StarMoe-org 的最新发布，newer 为 true 表示有新版本。
- 在列表页：`screen`、`busy`、`message`、`progress`。
- 在演出里：
  - `phase`
  - `live {id,name}`
  - `time`、`duration`、`paused`、`speed`
  - `chapters [{index,label,start,end,current}]`
  - `characters`（人数）
  - `cast [{n,id,name,shown?}]`（`shown` 为 false 是这时不在台上）
  - `camera {position,forward,fov,follow,keyframes,use_keyframes,track,track_view?,track_distance?}`
  - `practice {mirror,loop {enabled,active,gap,start,end},counting_down,bookmarks [{index,time,label}],member,solo,stickers,has_stickers,effects,hidden_renderers,blur,blur_removed,blur_now,map}`
  - `quality {active,output_size,render_size}`
  - `recorder {busy,stage,progress,status,last_result,last_output,last_ok}`

### list_lives `{query?, limit?=30}`
返回 `{total, shown, lives:[{id, name, setlist:[…]}]}`。query 可以是名称或编号的一部分。

### enter_live `{id, audience?=true}` / exit_live `{}`
进入或退出演出，调用后立刻返回，用 status 查看进度。

### playback `{action, time?, value?}`
action 可选：
- play、pause
- seek：跳到 `time`
- speed：倍速 `value`，只能是 0.25、0.5、0.75、1 或 2（不是 1 时没有声音）
- step：逐帧，`value` 为 ±1
- chapter：跳到章节，`value` 是章节序号

返回 `{time, paused, speed, chapter}`。

### camera `{preset?, position?, look_at?, fov?, roll?, follow?, use_keyframes, track?, track_view?, track_distance?}`
直接摆当前机位。preset 可选 front、close、high、left、right。
- 改机位会关掉关键帧机位，除非同时传 `use_keyframes:true`。
- 只传 `{"use_keyframes":true}` 就是打开关键帧机位。
- `follow`：镜头看向第 n 个角色，只转向、不移动。
- `track`：跟拍第 n 个角色（0 停止，机位留在原处）。镜头随这个角色在舞台上移动，方向固定、不随角色转身：`track_view` 为 front（从观众席方向，面对面看脸）、back（在身后，和角色同一朝向）、left、right、top（俯视），`track_distance` 为距离（米，1.5–20，默认 5）。开始跟拍时视角设为 40°，同时给的 fov 优先。用手绕着转过之后，再给一次 track_view（同一个也行）会转回这个方向本来的角度。给 preset、position 或 look_at 会停止跟拍。

返回当前机位。

### keyframes `{action, …}`
编辑用户的镜头关键帧（运镜）。所有 action 都返回：
- `keyframes:[{index,time,ease,position,forward,fov,roll,follow}]`
- `use_keyframes`
- `can_undo`、`can_redo`
- `schemes`（已保存的方案名）

各 action：
- `list`：只读。
- `set {keyframes:[…]}`：整套替换，作为一步可以撤销。
  - 每项需要 `time`、`position`，以及 `look_at` 或 `forward`。
  - 可选字段：`fov`（默认 50）、`roll`（默认 0）、`follow`（默认 0）、`ease`（默认 smooth）。
  - list 输出的数组可以原样传回给 set。
  - 两个关键帧至少间隔 0.01 秒。
- `add {time?, position?, look_at?/forward?, fov?, roll?, follow?, ease?}`：添加一个关键帧。没给的机位参数取当前机位。
- `update {index, …}`：修改第 index 个（从 1 开始）。给 time 就把它移到这一秒。
- `delete {index}`、`clear`、`undo`、`redo`。
- 命名方案（用户可以在界面里切换）：
  - `save_scheme {name}`：把当前整套另存。
  - `load_scheme {name}`：载入，替换当前整套，可以撤销。
  - `list_schemes`
  - `delete_scheme {name}`
- 任何 action 都可以加 `use_keyframes`，同时打开或关闭关键帧机位。

### screenshot `{time?, width?=960, ui?=false}`
- 给了 time 会先暂停并跳到这一秒。width 范围 320–1920。ui=true 截整个屏幕（包括界面），只在有桌面时有效。
- `image` 是 JPG 图片地址。`result` 为 `{time, size, chapter, camera, characters:[…]}`。
- characters 里每项是 `{n, id, name, head_world, hip_world, head_px, distance, face_dir, facing, facing_dot}`。
- 每次约 0.3–1 秒。只需要位置时用 characters。

### characters `{time? | times? | start?,end?,step?=0.5, width?=960}`
- 不截图。取各个时刻的角色信息（字段同 screenshot），以及当时的机位 `camera {position,forward,fov}`。
- 返回 `{count, size, samples:[{time, chapter, camera, characters:[…]}]}`。
- 不给任何时间参数就取当前时刻。调用结束后播放头回到原来的位置。

### record `{action?="start", start, end, format?="mp4", height?=1080, fps?=60, audio?=true, use_keyframes?=false, quality?, output_dir?, panorama?="none", ipd?=6.4}`
- 立刻返回 `{started, frames, output_size, render_size, quality, output_dir, panorama, renders_per_frame}`。之后用 status 的 recorder 看进度和结果：last_ok、last_result、last_output。
- format 可选 mp4、jpg、png。height 可选 720、1080、1440、2160、2880、4320；jpg/png 还可以选 360、540，用来分析。
- **use_keyframes 默认是 false，会用当前机位录。** 要按运镜录，必须传 true。
- audio=true 时会先实时播放一遍这一段来录声音和 MC 口型，然后才逐帧渲染。这需要电脑有可用的音频输出；失败时改用 audio=false。
- quality 是只用于这一次的画质，字段同 quality 工具，比如 `{"preset":"best"}`。
- output_dir 是只用于这一次的输出文件夹，要写完整路径。
- panorama 录全景：`360`（单眼 2:1）、`180`（单眼 1:1）、`vr180`（左右眼并排 2:1）、`360_3d`（左眼在上 1:1）。以机位为中心、朝机位的水平方向，画面保持水平；暗角、镜头光晕这类屏幕效果不录。height 取 1920、2880、3840（360_3d 取 3840、5760）。ipd 是 3D 的两眼距离（厘米）。mp4 会写入全景信息，文件名带 `_360`、`_180`、`_LR_180`、`_TB_360`。每帧要渲染 5–62 次，比普通录制慢得多。
- `{"action":"cancel"}`：停止录制。已渲染的部分会保留，除非编码器 10 秒内收不完尾。
- 速度参考：jpg 720p 每秒约 40 帧以上；mp4 4K 每秒几帧；8K 每帧约 0.5 秒（用显卡编码时）。

### quality `{target?="preview"|"record", preset?, …}`
- 查看或修改观看画质（preview）或录制画质（record）。不给其他参数就只返回当前设置。
- preset 可选 original、high、best、extreme。
- 其余字段：super_sample、smaa、aniso、lod_bias、bloom、dither、monitor、codec（h264、h265、h265_gpu）、crf、ten_bit、chroma444、encoder_preset、png16、encoder_args。
- codec 的 h265_gpu 用显卡（NVIDIA）或 Mac 自带的编码芯片；Mac 上不支持 chroma444，encoder_preset 不起作用。
- encoder_args（仅 record）：附加编码参数，ffmpeg 写法，例如 `"-maxrate 40M -bufsize 80M"` 或 `"-x265-params aq-mode=3:psy-rd=2.0"`。接在其他设置之后，同一项以它为准；空字符串清除。只接受调整编码器的选项，不能改输入、输出和滤镜。
- 显卡内存不够时会自动降档，status 的 quality.active 显示实际用的设置。

### vr `{mode?="off"|"preview"|"steamvr"|"headset", scale?=0|1|2|3, smooth_turn?, wait?, action?, move?, look?, snapshot?=false, width?=1280}`（仅 Windows 和 Quest）
- 用 VR 看演出：按真人大小站在观看位置上。`preview` 在窗口里左右眼并排（鼠标拖动转头），`steamvr` 送到头显（要先开好 SteamVR）。开 steamvr 后可以带 `wait`（秒）等它启动好。在 Quest 上只有 `headset`，进演出就自动开。
- `action`：`next_spot`/`prev_spot` 换观看位置（开始的位置、正面、近景、台上、左侧、右侧、高远），`recenter` 回到当前位置的起点，`turn_left`/`turn_right` 转身 30°。`move` 沿视线水平走 [右, 上, 前]（米），`look` [转身度数, 低头度数]（低头只用于预览）。
- 返回 `{mode, rendering, status, eye_size, fps, refresh_hz, headset_tracked, hands, submitted, submit_error, spot, head, head_yaw, head_pitch}`；`snapshot:true` 另附窗口里的左右眼画面。开始录制会自动关掉 VR。

### practice `{mirror?, loop_start?, loop_end?, loop?, clear_loop?, gap?, bookmark?, index?, time?, label?, member?, solo?, stickers?, effects?, blur?, map?, map_size?, map_side?, map_camera?}`
学舞蹈用的练习功能，和界面「练习」抽屉是同一份。不给参数只返回状态（字段同 status 的 practice，另加 time、paused）。
- `mirror`：屏幕画面左右镜像；VR 里是整个场景左右对调，转头和走动仍照常。截图（ui=false）和录像不镜像；ui=true 截的是屏幕，是镜像的。
- 区间循环：`loop_start`、`loop_end`（秒），两个都给就打开循环；`loop` 开关（打开时不在区间里会跳到起点）；`clear_loop:true` 清除。放到终点时回到起点。`gap`（0–3 秒）：回到起点后先暂停倒数这么久再接着放，倒数时 `counting_down` 为 true。录制时不循环。
- 书签：`bookmark` 为 add（`time` 默认当前时间，可带 `label`）、rename（`index`、`label`）、delete（`index`）、go（`index`，跳过去）、loop（`index`：从这个书签到下一个设为循环并跳到开头）、clear。
- `member`（从 1 开始）加 `solo:true`：只显示这个成员，其他人不画出来（截图、录像和舞台大屏里也是）。跟拍用 camera 的 track。
- `stickers`：叠在镜头上的贴纸（`has_stickers` 为 false 时这场演出没有，开关不起作用）。
- `effects`：粒子和光斑特效。
- `blur`：景深、柔焦、动感/放射模糊和画面扭曲（内容自带的画面后期）。status 的 `blur_now` 列出内容此刻打开的种类（depth_of_field、soft_focus、motion_blur、distortion，不管开关），`blur_removed` 为 true 表示正被去掉。
- `map`：走位图（屏幕上的俯视小图，录像里没有）。`map_size` 为 small、medium、large；`map_side` 为 auto、top、bottom，表示观众在图的哪边（auto：镜像时在上，否则在下）；`map_camera` 画出相机和它拍到的范围（默认开）。打开时状态里的 `map` 有：
  - `centre`：地图中心。`[0,0]` 是主舞台；不是时画面在另一处布景，下面的位置都从那里算起。单位是米，x 向观众的右边，y 远离观众。
  - `members [{n,on_stage,x,y,in_picture,facing}]`：`on_stage` 为 false 表示此刻不在这处布景或没有显示；`in_picture` 表示在画面里；`facing` 为 0 时身体正对观众，90 朝观众的右边。
  - `camera {shown,x,y,height,facing,down,fov}`：`facing` 同上，`down` 是向下看的度数。
- `hidden_renderers`：此刻被隐藏的渲染器个数，用来确认隐藏生效。
- 镜像、停顿秒数、贴纸和特效开关是全局设置，下次打开还在；循环区间和书签按演出保存，再打开时区间还在但不自动循环。

## 5. 镜头关键帧的确切行为

- **作用范围**：一场演出只有一份关键帧，和界面上看到的是同一份，每次修改都会自动保存。时间用整场的时间轴。
- **只想改一首歌**：在这首歌前后各放一个普通机位帧，比如 front 机位 `position [0,3,-10.5]`、`look_at [0,2.2,0]`、`fov 50`，其他章节就不受影响。
- **首尾**：第一个关键帧之前，镜头保持第一个关键帧的机位；最后一个之后，保持最后一个的机位。
- **ease**：每个关键帧的 ease 决定镜头从上一个关键帧怎么走到这一个。
  - `smooth`：三次 Hermite 曲线，切线由前后的关键帧决定（按时间间隔加权的 Catmull-Rom），速度连续。和 linear 段相接时延续那一段的速度；和 ease 段相接时，交界处速度为 0；在 cut 之后或第一个关键帧处，按到下一帧的直线速度起步。
  - `linear`：匀速直线。
  - `ease`：smoothstep，两端速度为 0，也就是缓入缓出。
  - `cut`：镜头停在上一个关键帧的机位，到这个关键帧的时刻直接跳过来。用它来分镜头。
- **插值方式**：
  - 位置、朝向、fov、roll 都用同一个插值权重。
  - 朝向按四元数插值，插值的是方向，不是 look_at 那个点。所以两个关键帧看向不同的目标时，中间不一定一直对着某个点。要一直对准一个在移动的人，就加密关键帧，或者用 follow。
  - look_at 只在写入时换算成朝向，关键帧里存的是 position 和朝向（list 里的 forward）。
- **follow**：
  - 一段的跟随对象取这段开头那个关键帧的 follow。
  - 跟随时每一帧都把镜头对准该角色的头部，没有平滑，会带上头部的小晃动。位置照常插值。
  - 换跟随对象时，在关键帧处瞬间切换。
- **暂停时**：每次跳转后，按关键帧摆一次机位。

## 6. 构图参考

- 全体：`position [0,3,-10.5]`、`look_at [0,2.2,0]`、`fov 50`，也就是 front 机位。
- 半身：离人物 3–4 米，look_at 取头部下方约 0.2 米，fov 30–40。
- 特写：离人物 1.5–2.5 米，fov 15–25，机位在人物前方稍偏上。
- 低机位仰拍：y 取 0.4–0.8，舞台前沿可能会挡住画面，要截图确认。
- 高位俯拍：y 取 5–9，可以展示队形和地面图案。舞台正上方约 y≈7.5 处有强光，容易过曝。
- 先用 characters 确认主体在画面里、是正脸、没贴边，再截图看遮挡，最后才录制。

## 7. 限制和已知问题

- **跳转与连续播放不一致**：跳转后（seek，或 screenshot / characters 带 time），转场白光、粒子、花瓣这类效果和连续播放时不一定一样。以连续播放或 record 的结果为准。record 开始前会先预跑一段。
- **没有音乐数据**：目前还没有提供音乐节拍、段落、谁在唱哪句的接口，只能从画面（灯光变化、走位）或常识推断。
- **只能看静帧**：判断运动顺不顺，可以导出低分辨率 jpg 序列抽帧看，或者请用户看实时播放。
- **截图保存数量**：只保留最近 64 张。
- **输出位置**：Windows 默认在「视频/SekaiVL」，安卓的 MP4 在相册的 Movies/SekaiVL。
- **安卓后台**：程序切到后台时不会响应。

## 8. 工作守则

- 关键帧是用户的作品。clear、set、load_scheme 之前，先用 save_scheme 备份。
- 长时间录制（几分钟以上）开始前，先告诉用户预计要多久。
- 录制的产物在用户电脑上，报告时给出 status 里的 last_output 路径即可。

## 9. MCP（可选）

同一套工具也以 MCP（Streamable HTTP）的形式提供：`POST {{BASE}}/mcp`，请求头和上面一样。MCP 里截图直接以图片内容返回，其余行为相同。
