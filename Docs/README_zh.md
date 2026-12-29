<div align="center">
  <img src="../Assets/CrimsonX.ico" width="128" height="128" alt="CrimsonX Logo">
  
  # CrimsonX

  **一款带有图形界面的 VPN 客户端：为你的网络抓取、测试并负载均衡多份 Xray 配置。**  
  *自动抓取配置、智能负载均衡，以及无缝隧道——适用于 Windows。*

  <a href="../README.md">English</a> · <a href="README_fa.md">فارسی</a> · <b>简体中文</b> · <a href="README_ru.md">Русский</a>
</div>

---

##  概述

**CrimsonX** 是一款面向 Windows 的高级代理 / VPN 客户端，使用 C# 与 Avalonia UI 构建。它在底层使用 **Xray-core** 与 **sing-box** 引擎，并为其套上美观、易用的界面。

与常见客户端不同，CrimsonX 拥有一套**动态管线**：在后台持续拉取、测试并缓存最快的配置。它会自动在多个节点之间负载均衡流量，以保证不中断的高速连接。

##  主要特性

-  **代理与 VPN 一体化：** 使用 `Xray-core` 做代理与负载均衡，使用 `sing-box` 实现系统级的无缝 VPN 模式（TUN）。
-  **无缝切换机制：** 主动检查失效配置，并替换为可用配置。
-  **智能负载均衡：** 支持多种策略分流流量：
      - 轮询（Round Robin）：在全部活跃节点间平均分配连接。
      - 最低延迟（Least Ping）：经延迟最低的节点转发流量。
      - 最少连接（Least Load）：动态选择当前活跃连接最少的节点。
      - 随机（Random）：随机挑选节点，用于统计式分布。
-  **动态配置管线：** 自动从远程 worker 抓取、后台测试并缓存可用代理配置，下次启动时优先使用已缓存的配置。
-  **高级分流：** 
      - 按大洲排除（基于 Geo-IP 的路由）。
      - 启用广告拦截，过滤恶意与追踪请求。
      - 为特定应用或 IP 绕过代理（支持直连 UDP）。
-  **应用与游戏路由：** 专门的枢纽，为特定应用与游戏管理 TCP/UDP 路由、网卡绑定和区服匹配。
-  **局域网共享：** 通过本地网络共享你的 VPN 连接，可选启用用户名/密码认证。
-  **DNS 控制：** 内置安全的 DNS-over-HTTPS（DoH）与可自定义的系统 DNS，且仅在连接期间生效。域名解析跟随流量路径——走代理的应用经节点解析，直连/绕过的应用直接解析，因此失效节点无法拖垮本该不经代理的流量的 DNS。
-  **客户端旁路 DPI 与混淆：** 在内置引擎中拆分并延迟每一个 TLS / REALITY 配置以及每条 OpenVPN-over-TCP 隧道的 TLS 握手——**设置 → ADVANCED SETTINGS**（高级设置）中有一个开关和三个预设（LIGHT、BALANCED、STRONG），设置里"自定义配置"下另有面向 UDP 的 OpenVPN 与 WireGuard 的混淆选项。
-  **WARP：** 借助 aether 引擎，内置支持把 WARP 作为入口节点，有助于绕过限制。


##  截图

<img width="692" height="553" alt="Screenshot 2026-12-24 205935" src="https://github.com/user-attachments/assets/088fc434-d730-46f3-8c6f-e2fd7dfdc14f" />


##  安装

1. 前往 [Releases](https://github.com/RichTiTAN/CrimsonX/releases) 页面。
2. 下载最新的 `CrimsonX.zip`。
3. 将压缩包解压到你希望的目录。
4. 运行 `CrimsonX.exe`。

*注意：CrimsonX 需要 Windows 10 或更高版本。*

> **使用 Linux？** CrimsonX 也能在 Linux 上原生运行——见 [CrimsonX-Linux 仓库](https://github.com/RichTiTAN/CrimsonX-Linux)。

###  源码可见性

CrimsonX 3.3.4 及之后版本的源码发布在本仓库中，你可以看清程序到底做了什么，并自行构建。它并非开源：采用 [PolyForm Strict License 1.0.0](../LICENSE) 授权，允许个人及其他非商业用途，但不允许分发本软件或发布修改版本。

| | |
| --- | --- |
| 阅读代码 | 允许 |
| 为个人或其他非商业用途原样构建并运行 | 允许 |
| 发布分支（fork）或改动过的构建 | 不允许 |
| 商业使用 | 请先联系：CrimsonVPN.Support@proton.me |
| 官方发布构建 | 受 [CrimsonX EULA](../EULA.txt) 约束，该协议同样涵盖商业使用 |

3.3.3 及更早的版本以 **GNU 通用公共许可证（v3）** 发布。该授权未被撤销，其源码仍可在对应的发布标签与发布版本中获取。  

###  从源码构建

你需要 .NET 10 SDK。私有的 worker 地址与内置加密密钥放在一个**被 git 忽略**的文件里（`Services/AppSecrets.cs`），因此构建前先从模板生成它：

```
copy Services\AppSecrets.cs.example Services\AppSecrets.cs
```

然后打开 `Services/AppSecrets.cs`，填入你自己的 worker 地址，以及新生成的 32 字节缓存密钥和 16 字节 IV，再执行构建：

```
dotnet build CrimsonX.slnx
```

代理引擎（`Data\xray`、`Data\sing_box`、`Data\awg`、`Data\aether`、`Data\usque`、`Data\ipsec`）不在仓库中：发布包里附带预编译的二进制文件。缺少它们时程序仍可启动，但无法建立隧道。引擎构建脚本与测试套件不属于本仓库。

###  内置引擎二进制文件

| 引擎 | 文件 | 来源 |
| --- | --- | --- |
| Xray-core | `Data\xray\xray.exe` | 来自官方 [XTLS/Xray-core](https://github.com/XTLS/Xray-core/releases) 发布（v26.12.22）的原始可执行文件，未作修改，并附带该发布自带的 `geosite.dat` 和 `geoip.dat` 数据文件 |
| sing-box | `Data\sing_box\sing-box.exe` | 来自官方 [SagerNet/sing-box](https://github.com/SagerNet/sing-box/releases) 发布（v1.14.11）的原始可执行文件，未作修改 |
| Aether | `Data\aether\aether.exe` | 来自官方 [CluvexStudio/Aether](https://github.com/CluvexStudio/Aether/releases) 发布（v2.5.0）的原始可执行文件，未作修改 |
| amnezia-box | `Data\awg\amnezia-box.exe` | CrimsonX 基于我们对 [amnezia-vpn/amnezia-box](https://github.com/amnezia-vpn/amnezia-box) 的分支构建：[RichTiTAN/amnezia-box](https://github.com/RichTiTAN/amnezia-box) |
| usque-headless | `Data\usque\usque-headless.exe` | CrimsonX 基于我们对 [GeorgeXie2333/usque-app](https://github.com/GeorgeXie2333/usque-app) 的分支构建：[RichTiTAN/usque-headless](https://github.com/RichTiTAN/usque-headless) |
| crimsonipsec | `Data\ipsec\crimsonipsec.exe` | CrimsonX 基于我们对 [n0madic/go-ipsec](https://github.com/n0madic/go-ipsec) 的分支构建：[RichTiTAN/crimsonipsec](https://github.com/RichTiTAN/crimsonipsec) |

Xray-core、sing-box 和 Aether 是上游项目各自的可执行文件，直接从它们的 GitHub 发布页下载并原样附带。amnezia-box、usque-headless 与 crimsonipsec 含有 CrimsonX 的代码改动；其源码发布在上述分支中，每个分支的 README 都列出了相对上游的改动与构建方法，因此可以把附带的二进制与其源码做比对和核对。

你可以用自己编译的可执行文件替换 `Data\` 下的任意文件，但部分功能可能失效：

- **xray** —— 必须是 v26.12.22 或更新版本，且 `geosite.dat` / `geoip.dat` 必须与 `xray.exe` 放在一起：出站配置采用扁平结构，旧内核会拒绝交给它的每一份配置；广告拦截的 `geosite:` 规则在加载配置时解析（数据文件缺失会终止会话，因此文件不存在时程序会退回内置的追踪器列表）；旁路 DPI 会写入 `streamSettings.finalmask`，缺少该字段的旧版 Xray 会拒绝配置或丢失旁路效果。
- **sing-box** —— 旁路 DPI 使用 TLS 的 `fragment` 与 `record_fragment` 字段，应用与游戏的区域过滤会读取附带的 `rule_sets`；其他官方构建未必接受这些。
- **aether** —— 必须是 v2.5.0 或更新版本：WARP 引擎与旁路 DPI 会传入 `--opener`、`--fragment`、`--masque-sni` 和 `AETHER_MASQUE_MTU`，GOOL 会传入 `--nat64`。旧版 Aether 会拒绝这些参数。
- **amnezia-box**、**usque-headless**、**crimsonipsec** —— 这些是带有本应用专用参数与补丁的 CrimsonX 构建（AmneziaWG 支持、无头 MASQUE 引擎、IKEv2 sidecar）；上游官方二进制不提供这些功能。

运行时，`Data\cache\*.bin` 中的数据以 32 字节密钥加密；该密钥在首次使用时生成，通过 Windows DPAPI 绑定当前 Windows 用户，并保存在 `Data\cache\data.key` 中。`AppSecrets.cs` 中的密钥仅用于读取旧版本写入的数据，以及在 DPAPI 不可用时作为后备，因此升级不会丢失你的设置与已保存的凭据。  

##  安全与信任

默认连接路径并不是你掌控的隧道。CrimsonX 从远程来源抓取**公开发布的代理配置**，对它们进行测试，并把你的流量负载均衡到当前能回应的那些节点上。

- 那些服务器属于第三方。CrimsonX 不运营它们，也**无法控制它们的配置方式、由谁运营、记录了什么日志，或者是否安全**。
- 抓取到的节点可能配置错误、带有恶意，或由关心经过它的流量的人运营。它承载你的流量，是你的连接与目标之间唯一的中间人：它能看见你的地址、你访问的目标、你的 DNS 查询以及任何未使用 TLS 的流量，并且可以把这些全部记录下来。
- 请把默认路径视为适合日常浏览的手段，而不是隐私保证。

无论节点如何处理你的流量，**CrimsonX 本身不保存任何使用数据，也不发送任何遥测**：没有账号、没有分析统计、没有崩溃报告、也没有远程日志——日志与使用数据绝不会被上传。诊断信息只留在你的机器上：**DEBUG MODE** 默认关闭；开启时（或发生致命错误后），应用会把日志写入其日志目录下的本地 `error.log`，内置引擎也会把各自的日志写在各自的数据旁边。CrimsonX 自己发起的请求仅限于功能所需——获取与测试配置、在 GitHub 上检查更新与更新日志、Geo-IP 查询，以及你所选择的出口、WARP 或 Proton 服务。设置、已保存的配置与凭据只会存放在本地的加密存储中。

如果你的用途需要可信性，请使用你自己掌控的基础设施：

- **出口节点（Exit node）** —— 把你自己的服务器交给 CrimsonX 作为出口。流量仍会经过抓取到的节点，但会按你配置的协议从你的服务器离开——请选择加密协议（VLESS+REALITY/TLS、Trojan、Hysteria2、WireGuard、OpenVPN）——这样公网那一跳只能看到一条发往你服务器的加密流。那一跳仍能知道你连接了以及大约传输了多少数据，但看不到内容。
- **自定义配置（Custom config）** —— 粘贴你自己的 VLESS/VMess/Trojan/Shadowsocks、WireGuard、OpenVPN、IKEv2 或 AmneziaWG 配置，可来自你信任的服务商，也可来自你自己运行的服务器。自定义配置永不接触抓取池。
- **用你自己的服务器作为第一跳，配合分流或 WARP**，如果这更贴合你的使用方式。
- **Proton VPN 出口节点** —— Locations 浮层与 EXIT NODE 卡片同样提供 Proton VPN 的免费服务器作为出口（带 Proton 标记的那些行）。出口是经 WireGuard 建立的无凭据 Proton 访客会话，因此你的流量会经 Proton 自己的基础设施、从你选择的国家离开，而不是经由抓取到的节点。这些服务器由 Proton 运营而非 CrimsonX，Proton 也为其服务公布了无日志政策；入口那一跳仍能知道你连接了 Proton 以及大约传输了多少数据。访客会话、密钥与服务器目录缓存在应用的加密存储中，可在设置里刷新。它比默认池更可信一步，但仍不是你掌控的基础设施。

> **请不要把默认连接用于敏感工作。** 没有出口节点或自定义配置时，你落到的节点的运营者会知道你的地址、你访问的站点与服务，以及任何未经 TLS 发送的内容——并且可以记录或加以利用。网银、工作账号与私人通信应当放在你自己运行的服务器上：把它设为出口节点，或作为自定义配置导入。

##  配置与用法

### 1. 连接模式
- **VPN 模式：** 使用 sing-box 创建虚拟网卡（TUN），强制全部系统流量走代理。
- **代理模式：** 设置 Windows 系统代理，让常规网页流量走代理。
- **清除代理模式：** 关闭系统代理设置，允许直接连接互联网，同时仍向手动配置了代理的应用提供代理端口。

### 2. 自定义配置
如果你不想依赖自动抓取，可以在设置页里直接放入最多 2 份自己的配置：VLESS/VMESS/Shadowsocks/Socks 分享链接、xray/sing-box 出站 JSON，或完整的 **OpenVPN**（`.ovpn`，含内联 `<ca>`/`<tls-crypt>`/`<tls-auth>` 块）、**WireGuard** 配置（`.conf`、`wireguard://` 分享链接、sing-box endpoint JSON 或 xray `wireguard` 出站 JSON）以及 **IKEv2** 配置（配置 JSON、`ikev2://` 分享链接、`.mobileconfig` 文件，或自定义配置下方的 **IKEV2** 按钮）。

直接粘贴即可（**Ctrl+V**），或按 **+** 按钮导入文件，也可以从已保存的配置里挑选。

**SAVED CONFIGS** 中的每一条都能复制出来——点击该行的复制图标，或直接点击该行——拿到的配置与你当初导入的完全一致，包括 `.ovpn` 注释与 `.conf` 键。已记住的 OpenVPN 用户名与密码永远不会出现在这段文本里：它们单独保存在应用的加密凭据存储中，只在隧道启动时附加到端点。

同一批配置也可以在 **应用与游戏** 标签页里按应用使用（每条规则一个自定义代理）。

**CUSTOM CONFIGS** 区域还有一个 **PER-CONFIG ADAPTER**（按配置绑定网卡）开关。开启后，两个输入框各有自己的网卡选择器，每份配置都从分配给它的网卡离开。

面板上的第三个开关 **OBFUSCATION**（混淆）会在每次 OpenVPN / WireGuard 握手前发送一串诱饵数据报——六个随机包、一个 STUN Binding Request 和一个 WebRTC ICE 连通性检查——这样隧道永远不会以可识别的首包开始（仅限 UDP，TCP 配置不受影响；服务器会丢弃这些诱饵）。与相邻的两个开关一样，它也是暂存的，等 **SUBMIT** 生效。

**AmneziaWG** 配置（`.conf` 或 sing-box `awg` endpoint JSON，含 `Jc`/`Jmin`/`Jmax`、`S1`-`S4`、`H1`-`H4`、`I1`-`I5`、`Hpk`、`Cpa`、AWG 3 时序以及 `RandomTrailers`/`DisableCookies`）由第二个引擎 `Data\awg\amnezia-box.exe`（Amnezia 的 sing-box 分支）拨号，其余配置继续使用附带的 sing-box。它们在自定义配置输入框与应用与游戏规则中可用，但不能作为出口节点。AmneziaWG 配置中的 `DNS =` 行会在该隧道内生效（它解析的名字经隧道发往配置中的解析器）；普通 WireGuard 与 OpenVPN 配置仍把 DNS 交给 CrimsonX。

### 3. 负载均衡策略
前往 **设置** 标签页调整 CrimsonX 分配连接的方式。如果你在下载大文件，建议使用 **Least Ping**（最低延迟）或 **Round Robin**（轮询）。  

### 4. 无缝切换
程序持续检查当前配置是否可用；若发现不可用，会在不中断你上网的情况下无缝替换为可用配置。

### 5. 应用与游戏配置路由
**应用与游戏** 标签页为热门游戏（Valorant、CS2、英雄联盟等）与应用（Discord、Telegram）提供预先配置好的路由方案。你可以分别对 TCP 和 UDP 流量做路由、绑定到指定网卡，或强制区域匹配，而不会影响全局系统 VPN。  

### 6. WARP
如有需要，可在程序主页启用 WARP，让应用内所有配置经 Cloudflare WARP 出网，以获得更好的连通性。

### 故障排查：
- 详细说明见 [Documentation 文档](Documentation_zh.md)。
- MASQUE、WireGuard、IKEv2 与 OpenVPN 的分享链接与 JSON 格式见 [Transports 文档](Transports_zh.md)。

##  许可

CrimsonX 3.3.4 及之后版本为源码可见（source available）。源代码采用 [PolyForm Strict License 1.0.0](../LICENSE) 授权；发布页上提供的构建则受 [CrimsonX 最终用户许可协议](../EULA.txt) 约束，安装或使用这些构建即表示你同意该 EULA。商业使用、再分发或任何其他授权事宜：**CrimsonVPN.Support@proton.me**。

3.3.3 及更早的版本以 **GNU 通用公共许可证（v3）** 发布。这些权利未被撤销，其对应源码仍可在相应的发布标签与发布版本中获取。

第三方组件仍遵循各自的许可证：见 [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt) 与 `Licenses` 文件夹。

---
<div align="center">
  <i>由 RichTiTAN 用 ❤️ 开发</i>
</div>

# 致谢与捐助  
作者：[ @itsTiTANVPN ](https://t.me/itsTitanVPN)  
联系：CrimsonVPN.Support@proton.me

__致谢：__  
xray: https://github.com/xtls/xray-core  
Sing_Box: https://github.com/SagerNet/sing-box  
Avalonia: https://github.com/avaloniaui  
Aether: https://github.com/CluvexStudio/Aether  
go-ipsec: https://github.com/n0madic/go-ipsec (crimsonipsec fork: https://github.com/RichTiTAN/crimsonipsec)  
usque: https://github.com/GeorgeXie2333/usque-app (usque-headless fork: https://github.com/RichTiTAN/usque-headless)  
awg: https://github.com/amnezia-vpn/amnezia-box (fork: https://github.com/RichTiTAN/amnezia-box)

__捐助：__ 
- 如果你想支持本项目或我本人，可以把任意金额发送到以下钱包地址之一：

USDT (BEP20)  
`0xFc1d71C22DC2604f6C13Ca540ed842535cbE6d75`

USDT (TRC20)  
`TNMaNGDMG7BzbjkXeiguFWzDHZ4hCUU9R8`

BITCOIN  
`bc1quzdzuhrfse520r0wkqgkvsl7nv354r8sj5u9f9`

TON  
`UQCB3bvk4nXMiokNWprb7CwPjurU8WOUfVSgAVXMMke0CxdW`


