# Transports (ترنسپورت‌ها)

[English](Transports.md) · **فارسی** · [简体中文](Transports_zh.md) · [Русский](Transports_ru.md)

CrimsonX لینک‌های اشتراک را با قراردادهای v2rayN می‌خواند (`type`، `path`، `host`، `sni`، `fp`، `alpn`، `serviceName`، `headerType`، `pbk`، `sid`، `spx`، `flow`، `fm`)، به‌همراه `h2Params` برای XHTTP و یک JSON به نام `mux` برای مالتی‌پلکس VLESS/VMess. خود Xray قالب لینک را تعریف نمی‌کند، پس این‌ها همان نام‌هایی هستند که هر پنل و کلاینتی تولید می‌کند.

تنظیمات استریم به‌صورت `method` نوشته می‌شود. کانفیگ‌هایی که هنوز فیلد قدیمی `network` را دارند کار می‌کنند، چون هر خواننده هر دو را می‌پذیرد.

## ترنسپورت‌های پشتیبانی‌شده

| ترنسپورت | پذیرفته می‌شود | نکات |
|-----------|----------|-------|
| `raw` / `tcp` | بله | به‌صورت `raw` نوشته می‌شود؛ `headerType=http` هدر HTTP را با `path` + `host` می‌سازد |
| `ws` | بله | `path` + `host`؛ فیلد early-data ندارد |
| `grpc` | بله | `serviceName` (`path` به‌عنوان نام مستعار آن پذیرفته می‌شود)، `authority`، `mode=multi` ← `multiMode` |
| `httpupgrade` | بله | `path` + `host` |
| `xhttp` / `splithttp` | بله | هر دو نام خوانده می‌شوند؛ به‌صورت `xhttp` با `path`، `host`، `mode`، `extra`، `h2Params` نوشته می‌شود |
| `kcp` / `mkcp` | بله | `mtu`، `tti`، `uplinkCapacity` (`up`)، `downlinkCapacity` (`down`)، `cwndMultiplier`، `maxSendingWindow`؛ فیلدهای قدیمی `header`/`seed` حذف شدند چون اکنون FinalMask مالک آن‌هاست |
| `masque` | بله | از طریق اسکیم `masque://` در بخش بعد |
| `h2`، `h3`، `http`، `quic` | خیر | از Xray حذف و در `http` ادغام شدند؛ از `xhttp` با `alpn=h2` یا `alpn=h3` استفاده کنید |

`hysteria` و `xdrive` در Xray وجود دارند اما در CrimsonX نحو لینک اشتراک ندارند، پس فقط به‌صورت کانفیگ دلخواه وارد می‌شوند؛ با این حال برای بررسی‌های زمینه‌ای زیر، به‌عنوان UDP-مانند و TCP-مانند دسته‌بندی می‌شوند (وقتی `alpn` شامل `h3` باشد، UDP-مانند).

## ماسک‌های نهایی (FinalMask)

`fm=` (یا `streamSettings.finalmask`) بایت به بایت منتقل می‌شود. هستهٔ همراه این انواع ماسک را می‌پذیرد:

| اسلات | انواع |
|------|-------|
| `tcp` | `filter`، `header-custom`، `proxy-protocol`، `fragment`، `sudoku`، `xmc` |
| `udp` | `filter`، `header-custom`، `mkcp-legacy`، `noise`، `salamander`، `sudoku`، `xdns`، `xicmp`، `realm`، `udphop`، `turn` |

پریست‌های دور زدن DPI مقدار `fragment` (LIGHT، BALANCED، STRONG) و `turn` ساخته‌شده از سرورهای TURN و نام کاربری و رمز ذخیره‌شده در پنل تنظیمات (TURN، فقط اتصال‌های UDP، و تنها زمانی که هر سه پر شده باشند) را می‌نویسند.

## مالتی‌پلکس VLESS/VMess

Mux یک بلوک `settings.multiplex` روی خروجی‌های VLESS و VMess است (`maxInnerConns`، `xudpMaxInnerConns`، `maxReuseTimes`، `xudpMaxReuseTimes`، `xudpProxyUDP443`). Config Builder آن را به‌صورت پارامتر لینک `mux` می‌نویسد و شیء قدیمی `outbounds[].mux` هنگام خواندن کانفیگ به `settings.multiplex` منتقل می‌شود.

هر ترنسپورت کجا استفاده می‌شود:

- **کانفیگ دلخواه** (JSON خام یا لینک اشتراک): همهٔ موارد بالا.
- **نود خروجی دلخواه**: ترنسپورت‌های مخصوص Xray مجازند، اما ترنسپورت‌های UDP نه.
- **پروکسی دلخواه برنامه‌ها و بازی‌ها**: فقط ترنسپورت‌هایی که sing-box می‌تواند dial کند، و فقط TCP.
- **ترنسپورت‌های UDP** (`kcp`، `masque` روی HTTP/3، `xhttp` با `alpn=h3`): فقط کانفیگ‌های دلخواه، چون زنجیره‌ها و قواعد برنامه‌ها از یک پروکسی TCP محلی عبور می‌کنند.

### کانفیگ‌های تونل در نود خروجی و پروکسی برنامه

هر دو بخش، کانفیگ‌های تونل بخش‌های زیر را هم می‌پذیرند، همان‌طور که استخر و دو اسلات کانفیگ دلخواه می‌پذیرند. این‌ها اصلاً ترنسپورت استریم Xray نیستند: نود خروجی یکی از آن‌ها را به‌عنوان endpoint داخل زنجیره نگه می‌دارد و پروکسی برنامه آن را به‌صورت تونلی اجرا می‌کند که یک پورت SOCKS لوپ‌بک ارائه می‌دهد.

| کانفیگ تونل | نود خروجی دلخواه | پروکسی دلخواه برنامه‌ها و بازی‌ها |
|---------------|------------------|---------------------------|
| OpenVPN — متن `.ovpn` یا endpoint با `openvpn-client`، `udp` یا `tcp` | بله | بله |
| WireGuard — لینک `wireguard://`، فایل `.conf`، خروجی Xray یا endpoint سینگ‌باکس | بله | بله |
| AmneziaWG — هر مجموعه‌کلید `awg` یا `"type": "awg"` | خیر | بله |
| IKEv2 — لینک `ikev2://`، JSON پروفایل یا `.mobileconfig` | خیر | بله |

- نود خروجی داخل نمونهٔ sing-box زنجیره می‌شود و endpoint آن از طریق ترنسپورت ورودی زنجیره dial می‌شود، پس فقط آن دو نوعی واجد شرایط‌اند که sing-box می‌تواند به‌عنوان endpoint نگه دارد؛ AmneziaWG و IKEv2 موتور خودشان را لازم دارند و با پیام‌های "An AmneziaWG config cannot be used as the exit node" و "An IKEv2 config cannot be used as the exit node" رد می‌شوند.
- پروکسی برنامه هر نوع را از طریق موتور تونل اجرا می‌کند: endpointهای استاندارد sing-box، AmneziaWG و IKEv2 را در نمونه‌های جدا نگه می‌دارد و به هر کانفیگ یک پورت SOCKS لوپ‌بک می‌دهد که خروجی قواعد به آن dial می‌کند. به همین دلیل AmneziaWG و IKEv2 آن‌جا کار می‌کنند.
- نود خروجی OpenVPN پیش از زنجیره‌شدن به نام کاربری و رمز ذخیره‌شده نیاز دارد؛ زنجیره هر اتصال آداپتوری را که endpoint حمل کند حذف می‌کند.

## MASQUE

`masque://` یک افزودهٔ CrimsonX است: نه Xray و نه v2rayN هیچ لینک اشتراکی برای MASQUE تعریف نکرده‌اند، پس کلاینت‌های دیگر آن را نمی‌فهمند. JSONی که تولید می‌کند همان خروجی استاندارد MASQUE در Xray است.

```text
masque://user:pass@host:443?path=<uri-template>&host=<authority>&sni=<name>&alpn=h2|h3&fp=<fingerprint>&rdns=<ip,ip>#label
```

نمونهٔ کارکردی، آزمایش‌شده با Xray همراه (`xray -test` پاسخ OK می‌دهد):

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

- `path` فقط وقتی لینک آن را داشته باشد نوشته می‌شود؛ اگر نباشد، Xray به قالب داخلی خود `.well-known/masque/ip/{target}/{ipproto}/` برمی‌گردد.
- `alpn` به‌طور پیش‌فرض `h2` است. پروفایلی که ALPN آن `h2` دارد و `h3` ندارد TCP-مانند حساب می‌شود؛ هر چیز دیگر، از جمله `h3`، UDP-مانند است و بنابراین فقط کانفیگ دلخواه.
- پارسر همیشه `security: tls` می‌نویسد و هرگز REALITY، پس `fp` فقط به `tlsSettings.fingerprint` می‌رود.
- `rdns` مقدار `settings.remoteDNS` را پر می‌کند؛ Xray این ورودی‌ها را به‌عنوان آدرس IP بررسی می‌کند.
- `masqueSettings.host` همان `:authority` درخواست CONNECT-IP است و پارسر آن را فقط وقتی لینک `host` دارد می‌نویسد.
- احراز هویت مبتنی بر هدر در لینک فیلدی ندارد: JSON خام می‌تواند `masqueSettings.headers` را کنار `user`/`pass` بگذارد.
- WARP روی MASQUE هم نحو لینک ندارد: کانفیگ خام یک شیء `masqueSettings.warp` اضافه می‌کند.

## WireGuard

لینک‌ها از `wireguard://` یا نام مستعار `wg://` استفاده می‌کنند. کلید خصوصی در userinfo و بقیه در query قرار دارد.

```text
wireguard://<private-key>@host:51820?publickey=<peer-public-key>&address=10.0.0.2/32&allowedips=0.0.0.0/0&keepalive=25#wg-demo
```

کلیدهای query پذیرفته‌شده (نام‌های مستعار در پرانتز): `publickey` (`public_key`، `pk`، `peerpublickey`)، `address` (`ip`، `local_address`)، `allowedips` (`allowed_ips`، `allowedip`)، `psk` (`presharedkey`، `pre_shared_key`)، `keepalive` (`persistentkeepalive`، `persistent_keepalive`؛ `25-50` به‌صورت `25` خوانده می‌شود)، `reserved` (`a+b+c`)، `mtu`، `listenport` (`listen_port`)، `workers`، `dns`. کلید خصوصی، سرور و پورت هم می‌توانند در query به‌صورت `privatekey`/`secretkey`، `host`/`server`/`remote` و `port`/`server_port` بیایند.

### JSON وایرگارد در هر دو گویش

یا خروجی Xray را بچسبانید یا endpoint سینگ‌باکس؛ هر دو پذیرفته می‌شوند و هر دو پیش از شروع تونل به قالب sing-box بازنویسی می‌شوند.

خروجی Xray — `protocol: wireguard`، همه‌چیز زیر `settings`، پیرها از یک `endpoint` ترکیبی و کلیدهای camelCase در Xray استفاده می‌کنند:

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

endpoint سینگ‌باکس — `type: wireguard`، کلیدهای snake_case و پیرها به `address` + `port` تقسیم می‌شوند:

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

هر ورودی زیر در پایان به همان endpoint دومی تبدیل می‌شود که در بالا آمد:

| ورودی | نکات |
|-------|-------|
| لینک `wireguard://` / `wg://` | همان قالب ابتدای این بخش |
| فایل `.conf` | در `[Interface]`: Address/PrivateKey/MTU/ListenPort و در `[Peer]`: Endpoint/PublicKey/PresharedKey/AllowedIPs/PersistentKeepalive |
| endpoint سینگ‌باکس | یک شیء مستقل `{"type":"wireguard", …}` یا یک ورودی در `"endpoints": [ … ]` |
| خروجی سینگ‌باکس | ورودی `outbounds` با `"type": "wireguard"` |
| خروجی Xray | `{"protocol":"wireguard","settings":{…}}` |
| شیء مسطح قدیمی | `private_key` + `peer_public_key` + `server`/`address` + `server_port` |

- `allowed_ips` به‌طور پیش‌فرض `0.0.0.0/0, ::/0` و پورت پیر `51820` است.
- `mtu`، `listen_port` و `workers` فقط وقتی ورودی آن‌ها را داشته باشد نوشته می‌شوند.
- فایل JSONی که چند `endpoints` دارد اولین مورد پشتیبانی‌شده را نگه می‌دارد و تعداد موارد رد‌شده را در لاگ می‌نویسد.

### AmneziaWG

هر مقدار AmneziaWG را اضافه کنید — در query لینک، در `.conf` یا با چسباندن `"type": "awg"` — و endpoint به موتور AmneziaWG می‌رود: `type` به `awg` تبدیل می‌شود، `useIntegratedTun: false` اضافه می‌شود، پیرها `reserved` را از دست می‌دهند و `pre_shared_key` به `preshared_key` تبدیل می‌شود.

| کلید ورودی | فیلد endpoint |
|-----------|----------------|
| `jc`، `jmin`، `jmax` | همان نام‌ها، عدد صحیح |
| `s1` … `s4` | همان نام‌ها، عدد صحیح |
| `h1` … `h4` | همان نام‌ها، رشته |
| `i1` … `i5` | همان نام‌ها، رشته |
| `hpk` / `headerprotectionkey` | `header_protection_key` |
| `cpa` / `contentpaddingaddition` | `content_padding_addition` |
| `rekeyaftertime` | `rekey_after_time` |
| `rekeytimeout` | `rekey_timeout` |
| `rejectaftertime` | `reject_after_time` |
| `keepalivetimeout` | `keepalive_timeout` |
| `maxhandshakeattempts` | `max_handshake_attempts` |
| `randomtrailers` | `random_trailers` |
| `disablecookies` | `disable_cookies` |

`dns` در لینک یا `DNS` در `.conf` را خود نمونهٔ AmneziaWG برمی‌دارد و آدرس‌های IP ساده را با پورت اختیاری می‌پذیرد؛ `jmin` بزرگ‌تر از `jmax` رد می‌شود.

## IKEv2

```text
ikev2://user:pass@host:500?psk=<shared-secret>&remote_id=<id>&local_id=<id>&dns=1.1.1.1&mtu=1400#ikev2-demo
```

کلیدهای query پذیرفته‌شده (نام‌های مستعار در پرانتز): `psk` (`pre_shared_key`، `preshared_key`، `shared_secret`)، `auth` (`auth_method`، `method` — `eap`/`eap-mschapv2` یا `psk`)، `remote_id` (`remote_identifier`، `remoteid`، `idr`)، `local_id` (`local_identifier`، `localid`، `idi`)، `ca` (`ca_pem`، `certificate_authority` — متن PEM یا base64)، `dns` (`dns_server`)، `mtu`، `port`/`server_port`، `name` (`label`، `tag`).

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

- همین شیء از query لینک، از JSON خام (`type: ipsec` یا `type: ikev2`، به‌تنهایی یا داخل `endpoints`) و از پروفایل `.mobileconfig` خوانده می‌شود؛ هر سه به قالب بالا نرمال می‌شوند.
- `auth` اختیاری است: بدون آن، وجود کلید مشترک بدون نام کاربری یعنی `psk` و هر چیز دیگر یعنی `eap`. در حالت `eap` مقدار `local_id` به‌طور پیش‌فرض همان نام کاربری است.
- گواهی‌های کلاینت EAP-TLS پشتیبانی نمی‌شوند؛ کلیدهای `cert`، `client_cert`، `client_certificate`، `p12` و مشابه آن‌ها رد می‌شوند. از نام کاربری و رمز، یا کلید مشترک استفاده کنید.
- نبودِ نام کاربری یا رمز در حالت EAP هنگام ورود خطا نیست: اطلاعات ورود بعداً پرسیده می‌شود.

## OpenVPN

OpenVPN اسکیم URI ندارد: متن `.ovpn` را همراه بلوک‌های درون‌خطی آن (`<ca>`، `<cert>`، `<key>`، `<tls-auth>`، `<tls-crypt>`، `<tls-crypt-v2>`، `<auth-user-pass>`) بچسبانید.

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

هر فیلدی که PEM حمل می‌کند آرایه‌ای از خطوط است، همان‌طور که مستندات sing-box می‌نویسد. sing-box پیش از تجزیه، ورودی‌ها را با `\n` به هم می‌چسباند، پس یک رشته که خودش خطوط جدید دارد همان ورودی است — و همین شکل جمع‌شده است که CrimsonX داخلی ذخیره می‌کند، چون `NormalizePem` endpoint چسبانده‌شده را به یک رشتهٔ نرمال‌شده جمع می‌کند.

شیء `tls` یک سه‌گانهٔ `ca`/`cert`/`key` نیست. بلوک‌های درون‌خطی این‌طور نگاشت می‌شوند:

| دستور | فیلد |
|-----------|-------|
| `<ca>` | `tls.certificate` |
| `<cert>` | `tls.client_certificate` |
| `<key>` | `tls.client_key` |
| `<tls-auth>` / `<tls-crypt>` / `<tls-crypt-v2>` | `tls.control_wrap` = `{ "type": "tls_auth" \| "tls_crypt" \| "tls_crypt_v2", "key": […] }` به‌همراه `direction` از `key-direction` برای `tls_auth` |
| `verify-x509-name` | `tls.server_name` (+ `tls.server_name_type`، پیش‌فرض `name`) |
| `remote-cert-tls`، `ns-cert-type`، `remote-cert-ku`، `remote-cert-eku`، `peer-fingerprint` | `tls.remote_certificate_tls`، `tls.ns_certificate_type`، `tls.remote_certificate_ku`، `tls.remote_certificate_eku`، `tls.peer_fingerprint` |
| `tls-version-min`، `tls-version-max`، `tls-cipher`، `tls-groups` | `tls.version_min`، `tls.version_max`، `tls.cipher`، `tls.groups` |

sing-box از این فیلدها چه می‌خواهد:

- در حالت `tls`، خود `tls` الزامی است.
- یکی از `tls.certificate`، `tls.certificate_path` یا `tls.peer_fingerprint` لازم است و `certificate` با `certificate_path` تداخل دارد.
- `tls.client_certificate` و `tls.client_key` باید هر دو مقدار داشته باشند یا هر دو خالی؛ هر کدام یک دوقلوی `*_path` دارد که با شکلِ محتوایی تداخل می‌کند.
- `tls.peer_fingerprint` اثر انگشت SHA-256 برگهٔ سرور را نگه می‌دارد: ۶۴ کاراکتر هگزادسیمال با حروف کوچک، بدون جداکننده.
- `tls.remote_certificate_tls` پیش‌فرض `server` است و با `tls.remote_certificate_eku` تداخل دارد؛ دومی نام OpenSSL، OID یا نام‌های مستعار `server`/`client` را می‌پذیرد.
- `tls.certificate_profile` یکی از `legacy` (پیش‌فرض)، `preferred`، `insecure` یا `suiteb` است؛ `tls.version_min` پیش‌فرض `1.2` است.
- `tls.control_wrap.type` یکی از `tls_auth`، `tls_crypt` یا `tls_crypt_v2` است؛ `direction` (`server`/`client`) فقط برای `tls_auth` وجود دارد و وقتی خالی باشد کلید دوطرفه استفاده می‌شود.

باقی پروفایل به‌صورت فیلدهای endpoint منتقل می‌شود: `proto` ← `network` (با `servers[].network` روی هر خط `remote` که proto دیگری را نام می‌برد)، `remote-random` ← `remote_random`، `auth-user-pass` ← `username`/`password`، `auth-retry` ← `auth_retry`، `data-ciphers`/`cipher` ← `data_ciphers`، `data-ciphers-fallback`، `auth` (با حروف بزرگ)، `tun-mtu`/`mtu` ← `mtu`، `mssfix` ← `mss_fix` یا `mss_fix_disabled`، `reneg-sec`/`reneg-bytes`/`reneg-pkts` ← `renegotiate_interval`/`renegotiate_bytes`/`renegotiate_packets`، `ping`/`ping-restart` ← `ping_interval`/`ping_restart`، `tls-timeout`، `handshake-window`، `explicit-exit-notify`، `fragment`، `comp-lzo` ← `compression_lzo`، `compress` ← `compression`، `allow-compression`، `redirect-gateway` (+ `redirect_gateway_flags`)، `redirect-private`، `block-ipv6`، `route-nopull`، `pull-filter` ← `pull_filters`.

sing-box بیش از آنچه پروفایل می‌دهد می‌پذیرد و CrimsonX این‌ها را خالی می‌گذارد: همهٔ دوقلوهای `*_path`، `topology`، `peer_address_ipv6`، `routes`، `route_gateway`، `route_metric`، `replay_window`، `replay_window_time`، `mss_fix_mode`، `static_challenge`، `static_challenge_echo`، `system`، `name` و `on_demand` (sing-box 1.15 و بالاتر).

حالت کلید استاتیک:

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

- `static_key` محتوای بلوک `<secret>` را حمل می‌کند؛ sing-box مقدار `static_key_path` را هم می‌پذیرد و `key_direction` (`server`/`client`) متعلق به همین حالت است — برای `tls-auth` جهت روی `tls.control_wrap.direction` می‌رود.
- `address` پیشوندها را نگه می‌دارد (`10.8.0.2/32`، `fd00::2/128`) و این‌جا الزامی است؛ در حالت `tls` آدرس‌ها می‌توانند از سرور بیایند.
- `cipher` در حالت کلید استاتیک الزامی است — `data_ciphers` جای آن را نمی‌گیرد — و `auth` (مثلاً `SHA256`) وقتی نوشته می‌شود که پروفایل آن را نام برده باشد. پروفایل‌های کلید استاتیک اصلاً شیء `tls` ندارند.
- `mode` به‌محض وجود هر مادهٔ TLS (`client`، `tls-auth`، `<ca>`/`<cert>`/`<key>` درون‌خطی، `remote-cert-tls`) به `tls` تبدیل می‌شود؛ در غیر این صورت بلوک `<secret>` آن را `static_key` می‌کند.
- کانفیگ‌های TAP (`dev tap*`، `dev-type tap`) رد می‌شوند؛ از TUN استفاده کنید.
- حالت کلید استاتیک فقط یک remote نگه می‌دارد — خطوط اضافی `remote` حذف و در لاگ ثبت می‌شوند — و هم `<secret>` درون‌خطی و هم آدرس `ifconfig` را لازم دارد.
- فایل‌های ارجاع‌شده نادیده گرفته می‌شوند: `ca`، `cert`، `key`، `tls-crypt` و `pkcs12` به‌صورت مسیر فایل با هشدار رد می‌شوند، پس مواد باید درون‌خطی باشند.
- `http-proxy`، `socks-proxy` و دستورهای سمت سرور `server`، `push`، `tls-server` با هشدار نادیده گرفته می‌شوند.
- فایل JSONی که از قبل endpoint با `openvpn-client` دارد هم پذیرفته می‌شود، همان‌طور که `"type": "openvpn"` پذیرفته می‌شود.








