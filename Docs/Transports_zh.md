# Transports（传输方式）

**English** · [فارسی](Transports_fa.md) · **简体中文** · [Русский](Transports_ru.md)

CrimsonX 使用 v2rayN 的约定读取分享链接（`type`、`path`、`host`、`sni`、`fp`、`alpn`、`serviceName`、`headerType`、`pbk`、`sid`、`spx`、`flow`、`fm`），此外还有用于 XHTTP 的 `h2Params`，以及用于 VLESS/VMess 多路复用的 `mux` JSON。Xray 本身并未定义链接格式，因此这些就是各家面板与客户端输出的字段名。

流设置以 `method` 写入。仍带有旧 `network` 字段的配置照常可用，因为每个读取端都同时接受两种写法。

## 支持的传输方式

| 传输 | 是否接受 | 说明 |
|-----------|----------|-------|
| `raw` / `tcp` | 是 | 以 `raw` 写入；`headerType=http` 时用 `path` + `host` 构造 HTTP 头 |
| `ws` | 是 | `path` + `host`；没有 early-data 字段 |
| `grpc` | 是 | `serviceName`（`path` 可作为其别名）、`authority`、`mode=multi` → `multiMode` |
| `httpupgrade` | 是 | `path` + `host` |
| `xhttp` / `splithttp` | 是 | 两个名字都读取；以 `xhttp` 写入，含 `path`、`host`、`mode`、`extra`、`h2Params` |
| `kcp` / `mkcp` | 是 | `mtu`、`tti`、`uplinkCapacity`（`up`）、`downlinkCapacity`（`down`）、`cwndMultiplier`、`maxSendingWindow`；旧的 `header`/`seed` 字段已被丢弃，因为现在由 FinalMask 负责 |
| `masque` | 是 | 通过下面的 `masque://` 方案 |
| `h2`、`h3`、`http`、`quic` | 否 | 已从 Xray 移除并并入 `http`；请改用 `xhttp` 配 `alpn=h2` 或 `alpn=h3` |

`hysteria` 与 `xdrive` 在 Xray 中存在，但在 CrimsonX 中没有分享链接语法，因此只能作为自定义配置进入；它们仍会被归类为类 UDP / 类 TCP（当 `alpn` 含 `h3` 时算类 UDP），用于下面的上下文检查。

## FinalMask（最终掩码）

`fm=`（或 `streamSettings.finalmask`）逐字节传递。内置内核接受以下掩码类型：

| 槽位 | 类型 |
|------|-------|
| `tcp` | `filter`、`header-custom`、`proxy-protocol`、`fragment`、`sudoku`、`xmc` |
| `udp` | `filter`、`header-custom`、`mkcp-legacy`、`noise`、`salamander`、`sudoku`、`xdns`、`xicmp`、`realm`、`udphop`、`turn` |

旁路 DPI 的预设会写入 `fragment`（LIGHT、BALANCED、STRONG）以及由设置面板中保存的 TURN 服务器、用户名与密码构成的 `turn`（TURN，仅 UDP 拨号，且三项都填写后才生效）。

## VLESS/VMess 多路复用

Mux 是 VLESS 与 VMess 出站上的 `settings.multiplex` 块（`maxInnerConns`、`xudpMaxInnerConns`、`maxReuseTimes`、`xudpMaxReuseTimes`、`xudpProxyUDP443`）。Config Builder 会把它写成 `mux` JSON 链接参数；读取配置时，旧的 `outbounds[].mux` 对象会被提升为 `settings.multiplex`。

各传输方式可用于何处：

- **自定义配置**（原始 JSON 或分享链接）：以上全部。
- **自定义出口节点**：允许仅 Xray 支持的传输，但不允许 UDP 传输。
- **应用与游戏自定义代理**：仅限 sing-box 能拨号的传输，且仅限 TCP。
- **UDP 传输**（`kcp`、基于 HTTP/3 的 `masque`、`alpn=h3` 的 `xhttp`）：仅限自定义配置，因为链与应用规则都要经过本地 TCP 代理。

### 出口节点与应用代理中的隧道配置

这两个面板也接受下面各节中的隧道配置，配置池与两个自定义配置槽同样如此。它们并不是 Xray 的流传输：出口节点把其中一个作为链内的 endpoint 保留，应用代理则把它当作一条隧道运行，并暴露一个回环 SOCKS 端口。

| 隧道配置 | 自定义出口节点 | 应用与游戏自定义代理 |
|---------------|------------------|---------------------------|
| OpenVPN —— `.ovpn` 文本或 `openvpn-client` endpoint，`udp` 或 `tcp` | 可 | 可 |
| WireGuard —— `wireguard://` 链接、`.conf`、Xray 出站或 sing-box endpoint | 可 | 可 |
| AmneziaWG —— 任意 `awg` 键组，或 `"type": "awg"` | 否 | 可 |
| IKEv2 —— `ikev2://` 链接、配置 JSON 或 `.mobileconfig` | 否 | 可 |

- 出口节点在 sing-box 实例内串联，其 endpoint 经链的入口传输拨号，因此只有 sing-box 能作为 endpoint 承载的那两种符合条件；AmneziaWG 与 IKEv2 需要各自的引擎，会被拒绝并提示 "An AmneziaWG config cannot be used as the exit node" 与 "An IKEv2 config cannot be used as the exit node"。
- 应用代理通过隧道引擎运行每一种配置：它把原版 sing-box endpoint、AmneziaWG 与 IKEv2 分放在各自实例中，并给每份配置一个回环 SOCKS 端口供规则出站拨号。这也是 AmneziaWG 与 IKEv2 在这里可用的原因。
- OpenVPN 出口节点还需要先保存用户名与密码才能串联；链会丢弃 endpoint 携带的任何网卡绑定。

## MASQUE

`masque://` 是 CrimsonX 的扩展：Xray 与 v2rayN 都没有定义 MASQUE 分享链接，因此其他客户端无法理解它。它生成的 JSON 就是标准的 Xray MASQUE 出站。

```text
masque://user:pass@host:443?path=<uri-template>&host=<authority>&sni=<name>&alpn=h2|h3&fp=<fingerprint>&rdns=<ip,ip>#label
```

可用示例（已用内置 Xray 验证，`xray -test` 返回 OK）：

```text
masque://love:secret@example.com:443?path=%2F.well-known%2Fmasque%2Fip%2F%7Btarget%7D%2F%7Bipproto%7D%2F&host=example.com&sni=example.com&alpn=h2&rdns=1.1.1.1,2606:4700:4700::1111&fp=chrome#MASQUE-H2-Demo
```

```json
{
  "protocol": "masque",
  "settings": {
    "address": "example.com",
    "port": 443,
    "remoteDNS": ["1.1.1.1", "2606:4700:4700::1111"]
  },
  "streamSettings": {
    "method": "masque",
    "masqueSettings": {
      "host": "example.com",
      "path": "/.well-known/masque/ip/{target}/{ipproto}/",
      "user": "love",
      "pass": "secret"
    },
    "security": "tls",
    "tlsSettings": {
      "serverName": "example.com",
      "alpn": ["h2"],
      "fingerprint": "chrome"
    }
  }
}
```

- 只有链接带 `path` 时才写入 `path`；缺失时 Xray 回退到内置的 `.well-known/masque/ip/{target}/{ipproto}/` 模板。
- `alpn` 默认为 `h2`。ALPN 含 `h2` 而不含 `h3` 的配置视为类 TCP；其余（包括 `h3`）算类 UDP，因此只能作为自定义配置。
- 解析器总是写 `security: tls`，从不写 REALITY，所以 `fp` 只用于 `tlsSettings.fingerprint`。
- `rdns` 填入 `settings.remoteDNS`；Xray 会按 IP 地址校验这些条目。
- `masqueSettings.host` 是 CONNECT-IP 请求的 `:authority`，只有链接带 `host` 时才写入。
- 基于头的认证在链接里没有对应字段：原始 JSON 可以把 `masqueSettings.headers` 放在 `user`/`pass` 旁边。
- 基于 MASQUE 的 WARP 也没有链接语法：需要在原始配置里加 `masqueSettings.warp` 对象。

## WireGuard

链接使用 `wireguard://`，或别名 `wg://`。私钥放在 userinfo 中，其余都在查询参数里。

```text
wireguard://<private-key>@host:51820?publickey=<peer-public-key>&address=10.0.0.2/32&allowedips=0.0.0.0/0&keepalive=25#wg-demo
```

接受的查询键（括号内为别名）：`publickey`（`public_key`、`pk`、`peerpublickey`）、`address`（`ip`、`local_address`）、`allowedips`（`allowed_ips`、`allowedip`）、`psk`（`presharedkey`、`pre_shared_key`）、`keepalive`（`persistentkeepalive`、`persistent_keepalive`；`25-50` 按 `25` 读取）、`reserved`（`a+b+c`）、`mtu`、`listenport`（`listen_port`）、`workers`、`dns`。私钥、服务器与端口也可以通过查询参数给出，分别为 `privatekey`/`secretkey`、`host`/`server`/`remote` 与 `port`/`server_port`。

### 两种写法的 WireGuard JSON

粘贴 Xray 出站或 sing-box endpoint 均可；两者都接受，并在隧道启动前统一改写成 sing-box 形式。

Xray 出站 —— `protocol: wireguard`，所有内容在 `settings` 下，peer 使用合并的 `endpoint` 与 Xray 的 camelCase 键：

```json
{
  "protocol": "wireguard",
  "settings": {
    "secretKey": "<private-key>",
    "address": ["10.0.0.2/32"],
    "mtu": 1420,
    "workers": 2,
    "peers": [
      {
        "endpoint": "example.com:51820",
        "publicKey": "<peer-public-key>",
        "preSharedKey": "<psk>",
        "keepAlive": 25,
        "allowedIPs": ["0.0.0.0/0", "::/0"],
        "reserved": [0, 0, 0]
      }
    ]
  }
}
```

sing-box endpoint —— `type: wireguard`，snake_case 键，peer 拆成 `address` + `port`：

```json
{
  "type": "wireguard",
  "private_key": "<private-key>",
  "address": ["10.0.0.2/32"],
  "mtu": 1420,
  "peers": [
    {
      "address": "example.com",
      "port": 51820,
      "public_key": "<peer-public-key>",
      "pre_shared_key": "<psk>",
      "allowed_ips": ["0.0.0.0/0", "::/0"],
      "persistent_keepalive_interval": 25
    }
  ]
}
```

以下每种输入最终都变成上面第二种（endpoint）：

| 输入 | 说明 |
|-------|-------|
| `wireguard://` / `wg://` 链接 | 本节开头那种形式 |
| `.conf` 文件 | `[Interface]` 的 Address/PrivateKey/MTU/ListenPort，`[Peer]` 的 Endpoint/PublicKey/PresharedKey/AllowedIPs/PersistentKeepalive |
| sing-box endpoint | 单独的 `{"type":"wireguard", …}` 对象，或 `"endpoints": [ … ]` 里的条目 |
| sing-box outbound | `outbounds` 里 `"type": "wireguard"` 的条目 |
| Xray outbound | `{"protocol":"wireguard","settings":{…}}` |
| 扁平的旧对象 | `private_key` + `peer_public_key` + `server`/`address` + `server_port` |

- `allowed_ips` 默认 `0.0.0.0/0, ::/0`，peer 端口默认 `51820`。
- `mtu`、`listen_port` 与 `workers` 只在输入带有它们时才写入。
- 含多个 `endpoints` 的 JSON 文件会保留第一个受支持的，并记录跳过了几个。

### AmneziaWG

只要加上任意一个 AmneziaWG 值——在链接查询里、`.conf` 里，或粘贴 `"type": "awg"`——endpoint 就转到 AmneziaWG 引擎：`type` 变为 `awg`，追加 `useIntegratedTun: false`，peer 去掉 `reserved`，`pre_shared_key` 变成 `preshared_key`。

| 输入键 | Endpoint 字段 |
|-----------|----------------|
| `jc`、`jmin`、`jmax` | 同名，整数 |
| `s1` … `s4` | 同名，整数 |
| `h1` … `h4` | 同名，字符串 |
| `i1` … `i5` | 同名，字符串 |
| `hpk` / `headerprotectionkey` | `header_protection_key` |
| `cpa` / `contentpaddingaddition` | `content_padding_addition` |
| `rekeyaftertime` | `rekey_after_time` |
| `rekeytimeout` | `rekey_timeout` |
| `rejectaftertime` | `reject_after_time` |
| `keepalivetimeout` | `keepalive_timeout` |
| `maxhandshakeattempts` | `max_handshake_attempts` |
| `randomtrailers` | `random_trailers` |
| `disablecookies` | `disable_cookies` |

链接里的 `dns` 或 `.conf` 里的 `DNS` 由 AmneziaWG 实例自行接管，接受纯 IP 地址（可带端口）；`jmin` 大于 `jmax` 会被拒绝。

## IKEv2

```text
ikev2://user:pass@host:500?psk=<shared-secret>&remote_id=<id>&local_id=<id>&dns=1.1.1.1&mtu=1400#ikev2-demo
```

接受的查询键（括号内为别名）：`psk`（`pre_shared_key`、`preshared_key`、`shared_secret`）、`auth`（`auth_method`、`method` —— `eap`/`eap-mschapv2` 或 `psk`）、`remote_id`（`remote_identifier`、`remoteid`、`idr`）、`local_id`（`local_identifier`、`localid`、`idi`）、`ca`（`ca_pem`、`certificate_authority` —— PEM 文本或 base64）、`dns`（`dns_server`）、`mtu`、`port`/`server_port`、`name`（`label`、`tag`）。

```json
{
  "type": "ipsec",
  "server": "example.com",
  "server_port": 500,
  "auth": "eap",
  "username": "user",
  "password": "pass",
  "remote_id": "vpn.example.com",
  "local_id": "user",
  "ca": "-----BEGIN CERTIFICATE-----\n…",
  "dns": "1.1.1.1",
  "mtu": 1400
}
```

- 同一个对象可以从链接查询、原始 JSON（`type: ipsec` 或 `type: ikev2`，单独或放在 `endpoints` 中）以及 `.mobileconfig` 配置里读取；三者都归一化为上面的形状。
- `auth` 可省略：没有它时，有预共享密钥且没有用户名即为 `psk`，其余都算 `eap`。在 `eap` 模式下 `local_id` 默认为用户名。
- 不支持 EAP-TLS 客户端证书；`cert`、`client_cert`、`client_certificate`、`p12` 等键会被拒绝。请使用用户名与密码，或预共享密钥。
- EAP 模式缺少用户名或密码在导入时不算错误：之后会再索要凭据。

## OpenVPN

OpenVPN 没有 URI 方案：直接粘贴 `.ovpn` 文本，包括其中的内联块（`<ca>`、`<cert>`、`<key>`、`<tls-auth>`、`<tls-crypt>`、`<tls-crypt-v2>`、`<auth-user-pass>`）。

```json
{
  "type": "openvpn-client",
  "mode": "tls",
  "network": "udp",
  "servers": [ { "server": "example.com", "server_port": 1194 } ],
  "remote_random": false,
  "tls": {
    "server_name": "vpn.example.com",
    "certificate": [
      "-----BEGIN CERTIFICATE-----",
      "MIIB… the CA",
      "-----END CERTIFICATE-----"
    ],
    "client_certificate": [
      "-----BEGIN CERTIFICATE-----",
      "MIIB… the client certificate",
      "-----END CERTIFICATE-----"
    ],
    "client_key": [
      "-----BEGIN PRIVATE KEY-----",
      "MIIE… the client key",
      "-----END PRIVATE KEY-----"
    ],
    "remote_certificate_tls": "server",
    "certificate_profile": "legacy",
    "version_min": "1.2",
    "control_wrap": {
      "type": "tls_crypt",
      "key": [
        "-----BEGIN OpenVPN Static key V1-----",
        "…",
        "-----END OpenVPN Static key V1-----"
      ]
    }
  },
  "username": "user",
  "password": "pass"
}
```

每个承载 PEM 的字段都是行数组，sing-box 的文档就是这样写的。sing-box 在解析前会用 `\n` 把这些条目拼起来，所以一段本身已含换行的字符串是同一种输入——CrimsonX 内部保存的正是这种折叠后的形式，因为 `NormalizePem` 会把粘贴进来的 endpoint 折叠成一段规范化字符串。

`tls` 对象并不是 `ca`/`cert`/`key` 三件套。内联块的对应关系如下：

| 指令 | 字段 |
|-----------|-------|
| `<ca>` | `tls.certificate` |
| `<cert>` | `tls.client_certificate` |
| `<key>` | `tls.client_key` |
| `<tls-auth>` / `<tls-crypt>` / `<tls-crypt-v2>` | `tls.control_wrap` = `{ "type": "tls_auth" \| "tls_crypt" \| "tls_crypt_v2", "key": […] }`，`tls_auth` 时再加 `key-direction` 得到的 `direction` |
| `verify-x509-name` | `tls.server_name`（外加 `tls.server_name_type`，默认 `name`） |
| `remote-cert-tls`、`ns-cert-type`、`remote-cert-ku`、`remote-cert-eku`、`peer-fingerprint` | `tls.remote_certificate_tls`、`tls.ns_certificate_type`、`tls.remote_certificate_ku`、`tls.remote_certificate_eku`、`tls.peer_fingerprint` |
| `tls-version-min`、`tls-version-max`、`tls-cipher`、`tls-groups` | `tls.version_min`、`tls.version_max`、`tls.cipher`、`tls.groups` |

sing-box 对这些字段的要求：

- 在 `tls` 模式下，`tls` 本身是必需的。
- `tls.certificate`、`tls.certificate_path`、`tls.peer_fingerprint` 三者必须有一个，且 `certificate` 与 `certificate_path` 互斥。
- `tls.client_certificate` 与 `tls.client_key` 必须同时设置或同时为空；两者各有 `*_path` 变体，与内容形式互斥。
- `tls.peer_fingerprint` 存放服务器叶证书的 SHA-256 指纹：64 个小写十六进制字符，无分隔符。
- `tls.remote_certificate_tls` 默认 `server`，与 `tls.remote_certificate_eku` 互斥；后者接受 OpenSSL 名称、OID 或别名 `server`/`client`。
- `tls.certificate_profile` 可为 `legacy`（默认）、`preferred`、`insecure` 或 `suiteb`；`tls.version_min` 默认 `1.2`。
- `tls.control_wrap.type` 为 `tls_auth`、`tls_crypt` 或 `tls_crypt_v2`；`direction`（`server`/`client`）仅对 `tls_auth` 存在，为空时密钥双向使用。

配置中其余的部分会作为 endpoint 字段原样带过去：`proto` → `network`（任何指明不同 proto 的 `remote` 行会带上 `servers[].network`）、`remote-random` → `remote_random`、`auth-user-pass` → `username`/`password`、`auth-retry` → `auth_retry`、`data-ciphers`/`cipher` → `data_ciphers`、`data-ciphers-fallback`、`auth`（转大写）、`tun-mtu`/`mtu` → `mtu`、`mssfix` → `mss_fix` 或 `mss_fix_disabled`、`reneg-sec`/`reneg-bytes`/`reneg-pkts` → `renegotiate_interval`/`renegotiate_bytes`/`renegotiate_packets`、`ping`/`ping-restart` → `ping_interval`/`ping_restart`、`tls-timeout`、`handshake-window`、`explicit-exit-notify`、`fragment`、`comp-lzo` → `compression_lzo`、`compress` → `compression`、`allow-compression`、`redirect-gateway`（+ `redirect_gateway_flags`）、`redirect-private`、`block-ipv6`、`route-nopull`、`pull-filter` → `pull_filters`。

sing-box 接受的字段比配置提供的更多，CrimsonX 会让这些保持为空：所有 `*_path` 变体、`topology`、`peer_address_ipv6`、`routes`、`route_gateway`、`route_metric`、`replay_window`、`replay_window_time`、`mss_fix_mode`、`static_challenge`、`static_challenge_echo`、`system`、`name`，以及 `on_demand`（sing-box 1.15 及以后）。

静态密钥模式：

```json
{
  "type": "openvpn-client",
  "mode": "static_key",
  "network": "udp",
  "servers": [ { "server": "example.com", "server_port": 1194 } ],
  "static_key": [
    "-----BEGIN OpenVPN Static key V1-----",
    "…",
    "-----END OpenVPN Static key V1-----"
  ],
  "address": ["10.8.0.2/32"],
  "peer_address": "10.8.0.1",
  "cipher": "AES-256-CBC",
  "auth": "SHA256"
}
```

- `static_key` 承载 `<secret>` 块的内容；sing-box 也接受 `static_key_path`，而 `key_direction`（`server`/`client`）属于这个模式——对 `tls-auth` 来说，方向写在 `tls.control_wrap.direction` 上。
- `address` 存放前缀（`10.8.0.2/32`、`fd00::2/128`），在这里是必需的；在 `tls` 模式下地址可以来自服务器。
- `cipher` 在静态密钥模式下是必需的——`data_ciphers` 不能替代它——而 `auth`（例如 `SHA256`）在配置写明时才写入。静态密钥配置完全不带 `tls` 对象。
- 只要出现任何 TLS 材料（`client`、`tls-auth`、内联 `<ca>`/`<cert>`/`<key>`、`remote-cert-tls`），`mode` 就变成 `tls`；否则若有 `<secret>` 块则为 `static_key`。
- TAP 配置（`dev tap*`、`dev-type tap`）会被拒绝；请使用 TUN。
- 静态密钥模式只保留一个 remote——多余的 `remote` 行会被丢弃并记录——并且同时需要内联 `<secret>` 与 `ifconfig` 地址。
- 引用的外部文件会被忽略：作为文件路径的 `ca`、`cert`、`key`、`tls-crypt` 与 `pkcs12` 会被跳过并给出警告，因此材料必须内联。
- `http-proxy`、`socks-proxy` 以及服务端指令 `server`、`push`、`tls-server` 会被忽略并给出警告。
- 已经包含 `openvpn-client` endpoint 的 JSON 文件同样被接受，`"type": "openvpn"` 也一样。








