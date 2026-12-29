# Transports (транспорты)

**English** · [فارسی](Transports_fa.md) · [简体中文](Transports_zh.md) · **Русский**

CrimsonX читает share-ссылки по соглашениям v2rayN (`type`, `path`, `host`, `sni`, `fp`, `alpn`, `serviceName`, `headerType`, `pbk`, `sid`, `spx`, `flow`, `fm`), плюс `h2Params` для XHTTP и `mux` JSON для мультиплексирования VLESS/VMess. Сам Xray формат ссылок не определяет, так что это те имена, которые выдают все панели и клиенты.

Настройки потока записываются как `method`. Конфиги, всё ещё несущие устаревшее поле `network`, продолжают работать, потому что каждый читатель принимает оба варианта.

## Поддерживаемые транспорты

| Транспорт | Принимается | Примечания |
|-----------|----------|-------|
| `raw` / `tcp` | да | пишется как `raw`; при `headerType=http` HTTP-заголовок собирается из `path` + `host` |
| `ws` | да | `path` + `host`; поля early-data нет |
| `grpc` | да | `serviceName` (`path` принимается как его алиас), `authority`, `mode=multi` → `multiMode` |
| `httpupgrade` | да | `path` + `host` |
| `xhttp` / `splithttp` | да | читаются оба имени; пишется как `xhttp` с `path`, `host`, `mode`, `extra`, `h2Params` |
| `kcp` / `mkcp` | да | `mtu`, `tti`, `uplinkCapacity` (`up`), `downlinkCapacity` (`down`), `cwndMultiplier`, `maxSendingWindow`; старые поля `header`/`seed` отброшены, теперь ими владеет FinalMask |
| `masque` | да | через схему `masque://` ниже |
| `h2`, `h3`, `http`, `quic` | нет | удалены из Xray и влиты в `http`; используйте `xhttp` с `alpn=h2` или `alpn=h3` |

`hysteria` и `xdrive` в Xray есть, но в CrimsonX для них нет синтаксиса share-ссылок, поэтому они приходят только как свои конфиги; они всё равно классифицируются как UDP-подобные и TCP-подобные (UDP-подобные, если `alpn` содержит `h3`) для проверок контекста ниже.

## Final masks (финальные маски)

`fm=` (или `streamSettings.finalmask`) переносится байт в байт. Встроенное ядро принимает такие типы масок:

| Слот | Типы |
|------|-------|
| `tcp` | `filter`, `header-custom`, `proxy-protocol`, `fragment`, `sudoku`, `xmc` |
| `udp` | `filter`, `header-custom`, `mkcp-legacy`, `noise`, `salamander`, `sudoku`, `xdns`, `xicmp`, `realm`, `udphop`, `turn` |

Пресеты обхода DPI пишут `fragment` (LIGHT, BALANCED, STRONG) и `turn`, собранный из TURN-серверов, пользователя и пароля, сохранённых в панели настроек (TURN, только UDP-соединения и только когда заполнены все три поля).

## Мультиплексирование VLESS/VMess

Mux — это блок `settings.multiplex` у исходящих VLESS и VMess (`maxInnerConns`, `xudpMaxInnerConns`, `maxReuseTimes`, `xudpMaxReuseTimes`, `xudpProxyUDP443`). Config Builder записывает его как JSON-параметр ссылки `mux`, а устаревший объект `outbounds[].mux` поднимается в `settings.multiplex` при чтении конфига.

Где можно применять каждый транспорт:

- **Свой конфиг** (сырой JSON или share-ссылка): всё вышеперечисленное.
- **Свой выходной узел**: транспорты только для Xray разрешены, UDP-транспорты — нет.
- **Свой прокси для приложений и игр**: только транспорты, которые умеет дозвониваться sing-box, и только TCP.
- **UDP-транспорты** (`kcp`, `masque` поверх HTTP/3, `xhttp` с `alpn=h3`): только свои конфиги, потому что цепочки и правила приложений идут через локальный TCP-прокси.

### Туннельные конфиги в выходном узле и прокси приложения

Обе панели также принимают туннельные конфиги из разделов ниже, как и пул и два слота своих конфигов. Это вовсе не потоковые транспорты Xray: выходной узел держит один из них как endpoint внутри цепочки, а прокси приложения запускает его как туннель, отдающий loopback SOCKS-порт.

| Туннельный конфиг | Свой выходной узел | Свой прокси для приложений и игр |
|---------------|------------------|---------------------------|
| OpenVPN — текст `.ovpn` или endpoint `openvpn-client`, `udp` или `tcp` | да | да |
| WireGuard — ссылка `wireguard://`, `.conf`, исходящая Xray или endpoint sing-box | да | да |
| AmneziaWG — любой набор ключей `awg` или `"type": "awg"` | нет | да |
| IKEv2 — ссылка `ikev2://`, JSON профиля или `.mobileconfig` | нет | да |

- Выходной узел подключается внутри экземпляра sing-box, а его endpoint дозванивается через входной транспорт цепочки, поэтому подходят только те два вида, которые sing-box может держать как endpoint; AmneziaWG и IKEv2 нужны свои движки, и они отклоняются с сообщениями "An AmneziaWG config cannot be used as the exit node" и "An IKEv2 config cannot be used as the exit node".
- Прокси приложения прогоняет каждый вид через туннельный движок: он держит стоковые endpoint sing-box, AmneziaWG и IKEv2 в отдельных экземплярах и выдаёт каждому конфигу loopback SOCKS-порт, куда дозванивается исходящее правил. Поэтому AmneziaWG и IKEv2 там и работают.
- Выходному узлу OpenVPN ещё нужно сохранить логин и пароль, прежде чем он сможет войти в цепочку; цепочка сбрасывает любую привязку к адаптеру, которую несёт endpoint.

## MASQUE

`masque://` — расширение CrimsonX: ни Xray, ни v2rayN не определяют share-ссылку для MASQUE, поэтому другие клиенты её не поймут. JSON, который она даёт, — это стандартное исходящее MASQUE для Xray.

```text
masque://user:pass@host:443?path=<uri-template>&host=<authority>&sni=<name>&alpn=h2|h3&fp=<fingerprint>&rdns=<ip,ip>#label
```

Рабочий пример, проверенный встроенным Xray (`xray -test` возвращает OK):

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

- `path` пишется только тогда, когда ссылка его несёт; если его нет, Xray откатывается на свой встроенный шаблон `.well-known/masque/ip/{target}/{ipproto}/`.
- `alpn` по умолчанию `h2`. Профиль, в ALPN которого есть `h2` и нет `h3`, считается TCP-подобным; всё остальное, включая `h3`, — UDP-подобным, а значит только своим конфигом.
- Парсер всегда пишет `security: tls` и никогда REALITY, поэтому `fp` идёт только в `tlsSettings.fingerprint`.
- `rdns` заполняет `settings.remoteDNS`; Xray проверяет эти записи как IP-адреса.
- `masqueSettings.host` — это `:authority` запроса CONNECT-IP, и парсер пишет его только при наличии `host` в ссылке.
- У аутентификации по заголовкам нет поля в ссылке: сырой JSON может положить `masqueSettings.headers` рядом с `user`/`pass`.
- У WARP-поверх-MASQUE синтаксиса ссылки тоже нет: сырой конфиг добавляет объект `masqueSettings.warp`.

## WireGuard

Ссылки используют `wireguard://` или алиас `wg://`. Приватный ключ лежит в userinfo, всё остальное — в query.

```text
wireguard://<private-key>@host:51820?publickey=<peer-public-key>&address=10.0.0.2/32&allowedips=0.0.0.0/0&keepalive=25#wg-demo
```

Принимаемые ключи query (алиасы в скобках): `publickey` (`public_key`, `pk`, `peerpublickey`), `address` (`ip`, `local_address`), `allowedips` (`allowed_ips`, `allowedip`), `psk` (`presharedkey`, `pre_shared_key`), `keepalive` (`persistentkeepalive`, `persistent_keepalive`; `25-50` читается как `25`), `reserved` (`a+b+c`), `mtu`, `listenport` (`listen_port`), `workers`, `dns`. Приватный ключ, сервер и порт тоже могут прийти в query как `privatekey`/`secretkey`, `host`/`server`/`remote` и `port`/`server_port`.

### WireGuard JSON в обеих диалектах

Вставьте исходящую Xray или endpoint sing-box; принимаются оба варианта, и оба переписываются в форму sing-box перед запуском туннеля.

Исходящая Xray — `protocol: wireguard`, всё внутри `settings`, пиры используют объединённый `endpoint` и camelCase-ключи Xray:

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

Endpoint sing-box — `type: wireguard`, snake_case-ключи, пиры разделены на `address` + `port`:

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

Каждый вход ниже в итоге становится endpoint'ом, показанным вторым:

| Вход | Примечания |
|-------|-------|
| Ссылка `wireguard://` / `wg://` | форма в начале этого раздела |
| Файл `.conf` | `[Interface]`: Address/PrivateKey/MTU/ListenPort; `[Peer]`: Endpoint/PublicKey/PresharedKey/AllowedIPs/PersistentKeepalive |
| Endpoint sing-box | отдельный объект `{"type":"wireguard", …}` или запись в `"endpoints": [ … ]` |
| Исходящая sing-box | запись в `outbounds` с `"type": "wireguard"` |
| Исходящая Xray | `{"protocol":"wireguard","settings":{…}}` |
| Плоский устаревший объект | `private_key` + `peer_public_key` + `server`/`address` + `server_port` |

- `allowed_ips` по умолчанию `0.0.0.0/0, ::/0`, порт пира по умолчанию `51820`.
- `mtu`, `listen_port` и `workers` пишутся только тогда, когда вход их несёт.
- JSON-файл с несколькими `endpoints` оставляет первый поддерживаемый и пишет в лог, сколько было пропущено.

### AmneziaWG

Добавьте любое значение AmneziaWG — в query ссылки, в `.conf` или вставив `"type": "awg"` — и endpoint переходит на движок AmneziaWG: `type` становится `awg`, добавляется `useIntegratedTun: false`, пиры теряют `reserved`, а `pre_shared_key` становится `preshared_key`.

| Ключ входа | Поле endpoint |
|-----------|----------------|
| `jc`, `jmin`, `jmax` | те же имена, целые |
| `s1` … `s4` | те же имена, целые |
| `h1` … `h4` | те же имена, строки |
| `i1` … `i5` | те же имена, строки |
| `hpk` / `headerprotectionkey` | `header_protection_key` |
| `cpa` / `contentpaddingaddition` | `content_padding_addition` |
| `rekeyaftertime` | `rekey_after_time` |
| `rekeytimeout` | `rekey_timeout` |
| `rejectaftertime` | `reject_after_time` |
| `keepalivetimeout` | `keepalive_timeout` |
| `maxhandshakeattempts` | `max_handshake_attempts` |
| `randomtrailers` | `random_trailers` |
| `disablecookies` | `disable_cookies` |

`dns` в ссылке или `DNS` в `.conf` забирает сам экземпляр AmneziaWG, и он принимает обычные IP-адреса с необязательным портом; `jmin` больше `jmax` отклоняется.

## IKEv2

```text
ikev2://user:pass@host:500?psk=<shared-secret>&remote_id=<id>&local_id=<id>&dns=1.1.1.1&mtu=1400#ikev2-demo
```

Принимаемые ключи query (алиасы в скобках): `psk` (`pre_shared_key`, `preshared_key`, `shared_secret`), `auth` (`auth_method`, `method` — `eap`/`eap-mschapv2` или `psk`), `remote_id` (`remote_identifier`, `remoteid`, `idr`), `local_id` (`local_identifier`, `localid`, `idi`), `ca` (`ca_pem`, `certificate_authority` — текст PEM или base64), `dns` (`dns_server`), `mtu`, `port`/`server_port`, `name` (`label`, `tag`).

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

- Один и тот же объект читается из query ссылки, из сырого JSON (`type: ipsec` или `type: ikev2`, отдельно или внутри `endpoints`) и из профиля `.mobileconfig`; все три нормализуются к форме выше.
- `auth` необязателен: без него общий ключ (PSK) плюс отсутствие имени пользователя означают `psk`, всё остальное — `eap`. В режиме `eap` `local_id` по умолчанию равен имени пользователя.
- Клиентские сертификаты EAP-TLS не поддерживаются; ключи `cert`, `client_cert`, `client_certificate`, `p12` и подобные отклоняются. Используйте логин и пароль или общий ключ (PSK).
- Отсутствие имени пользователя или пароля в режиме EAP при импорте не ошибка: учётные данные запрашиваются позже.

## OpenVPN

Схемы URI у OpenVPN нет: вставьте текст `.ovpn`, включая его инлайн-блоки (`<ca>`, `<cert>`, `<key>`, `<tls-auth>`, `<tls-crypt>`, `<tls-crypt-v2>`, `<auth-user-pass>`).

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

Каждое поле с PEM — это массив строк, именно так его пишет документация sing-box. sing-box склеивает записи через `\n` перед разбором, так что одна строка, уже содержащая переводы строк, — тот же вход; и именно эта свёрнутая форма хранится внутри CrimsonX, потому что `NormalizePem` сворачивает вставленный endpoint в одну нормализованную строку.

Объект `tls` — не трио `ca`/`cert`/`key`. Инлайн-блоки сопоставляются так:

| Директива | Поле |
|-----------|-------|
| `<ca>` | `tls.certificate` |
| `<cert>` | `tls.client_certificate` |
| `<key>` | `tls.client_key` |
| `<tls-auth>` / `<tls-crypt>` / `<tls-crypt-v2>` | `tls.control_wrap` = `{ "type": "tls_auth" \| "tls_crypt" \| "tls_crypt_v2", "key": […] }`, плюс `direction` из `key-direction` для `tls_auth` |
| `verify-x509-name` | `tls.server_name` (+ `tls.server_name_type`, по умолчанию `name`) |
| `remote-cert-tls`, `ns-cert-type`, `remote-cert-ku`, `remote-cert-eku`, `peer-fingerprint` | `tls.remote_certificate_tls`, `tls.ns_certificate_type`, `tls.remote_certificate_ku`, `tls.remote_certificate_eku`, `tls.peer_fingerprint` |
| `tls-version-min`, `tls-version-max`, `tls-cipher`, `tls-groups` | `tls.version_min`, `tls.version_max`, `tls.cipher`, `tls.groups` |

Что sing-box требует от этих полей:

- Сам `tls` обязателен в режиме `tls`.
- Нужно одно из `tls.certificate`, `tls.certificate_path` или `tls.peer_fingerprint`, и `certificate` конфликтует с `certificate_path`.
- `tls.client_certificate` и `tls.client_key` должны быть заданы оба или оба пусты; у каждого есть двойник `*_path`, конфликтующий с вариантом-содержимым.
- `tls.peer_fingerprint` содержит SHA-256 отпечаток листового сертификата сервера: 64 шестнадцатеричных символа в нижнем регистре, без разделителей.
- `tls.remote_certificate_tls` по умолчанию `server` и конфликтует с `tls.remote_certificate_eku`, который принимает имя OpenSSL, OID или алиасы `server`/`client`.
- `tls.certificate_profile` — `legacy` (по умолчанию), `preferred`, `insecure` или `suiteb`; `tls.version_min` по умолчанию `1.2`.
- `tls.control_wrap.type` — `tls_auth`, `tls_crypt` или `tls_crypt_v2`; `direction` (`server`/`client`) есть только у `tls_auth`, а при пустом значении ключ используется в обе стороны.

Остальная часть профиля переносится как поля endpoint: `proto` → `network` (с `servers[].network` у любой строки `remote`, называющей другой proto), `remote-random` → `remote_random`, `auth-user-pass` → `username`/`password`, `auth-retry` → `auth_retry`, `data-ciphers`/`cipher` → `data_ciphers`, `data-ciphers-fallback`, `auth` (в верхнем регистре), `tun-mtu`/`mtu` → `mtu`, `mssfix` → `mss_fix` или `mss_fix_disabled`, `reneg-sec`/`reneg-bytes`/`reneg-pkts` → `renegotiate_interval`/`renegotiate_bytes`/`renegotiate_packets`, `ping`/`ping-restart` → `ping_interval`/`ping_restart`, `tls-timeout`, `handshake-window`, `explicit-exit-notify`, `fragment`, `comp-lzo` → `compression_lzo`, `compress` → `compression`, `allow-compression`, `redirect-gateway` (+ `redirect_gateway_flags`), `redirect-private`, `block-ipv6`, `route-nopull`, `pull-filter` → `pull_filters`.

sing-box принимает больше, чем даёт профиль, и CrimsonX оставляет эти поля пустыми: все двойники `*_path`, `topology`, `peer_address_ipv6`, `routes`, `route_gateway`, `route_metric`, `replay_window`, `replay_window_time`, `mss_fix_mode`, `static_challenge`, `static_challenge_echo`, `system`, `name` и `on_demand` (sing-box 1.15 и новее).

Режим статического ключа:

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

- `static_key` несёт содержимое блока `<secret>`; sing-box также принимает `static_key_path`, а `key_direction` (`server`/`client`) относится к этому режиму — для `tls-auth` направление идёт в `tls.control_wrap.direction`.
- `address` хранит префиксы (`10.8.0.2/32`, `fd00::2/128`) и здесь обязателен; в режиме `tls` адреса могут прийти от сервера.
- `cipher` обязателен в режиме статического ключа — `data_ciphers` его не заменяет, — а `auth` (например, `SHA256`) пишется, когда профиль его называет. Профили со статическим ключом вообще не несут объект `tls`.
- `mode` становится `tls`, как только появляется любой TLS-материал (`client`, `tls-auth`, инлайн `<ca>`/`<cert>`/`<key>`, `remote-cert-tls`); иначе блок `<secret>` делает его `static_key`.
- TAP-конфиги (`dev tap*`, `dev-type tap`) отклоняются; используйте TUN.
- Режим статического ключа держит один remote — лишние строки `remote` отбрасываются и логируются — и требует и инлайн `<secret>`, и адрес из `ifconfig`.
- Файлы по ссылкам игнорируются: `ca`, `cert`, `key`, `tls-crypt` и `pkcs12` в виде путей к файлам пропускаются с предупреждением, поэтому материал должен быть инлайн.
- `http-proxy`, `socks-proxy` и серверные директивы `server`, `push`, `tls-server` игнорируются с предупреждением.
- JSON-файл, уже содержащий endpoint `openvpn-client`, тоже принимается, как и `"type": "openvpn"`.







