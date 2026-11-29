#!/usr/bin/env bash
# 在云端容器里装好 Barotrauma 专用服务端 + LuaCs + 本仓库的 TSM mod（符号链接，改完即生效）。
# 可重复运行。用法: bash tools/cloud-server/setup.sh
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
MOD="$REPO/T.S.M MISSIONS-问君此去几时还"
SC=/opt/steamcmd SRV=/opt/barotrauma-server TOOLS=/opt/baro-tools

dpkg --add-architecture i386
apt-get update -qq
apt-get install -y -qq lib32gcc-s1 lib32stdc++6 gcc >/dev/null

if [ ! -x "$SC/steamcmd.sh" ]; then
  mkdir -p "$SC"
  curl -sSL https://steamcdn-a.akamaihd.net/client/installer/steamcmd_linux.tar.gz | tar xz -C "$SC"
fi

# 服务端（app 1026340）和 LuaCs 工坊包（2559634234）都可以匿名下载；首次偶尔报 Missing configuration，重试即可
for i in 1 2 3 4; do
  "$SC/steamcmd.sh" +force_install_dir "$SRV" +login anonymous +app_info_update 1 \
    +app_update 1026340 validate +workshop_download_item 602960 2559634234 +quit > /tmp/steamcmd.log 2>&1 || true
  grep -q "fully installed" /tmp/steamcmd.log && grep -q "Downloaded item 2559634234" /tmp/steamcmd.log && break
done
grep -q "fully installed" /tmp/steamcmd.log

mkdir -p /root/.steam/sdk64
ln -sf "$SC/linux64/steamclient.so" /root/.steam/sdk64/steamclient.so
chmod +x "$SRV/DedicatedServer"

rm -rf "$SRV/LocalMods/LuaCsForBarotrauma"
cp -a "$SRV/steamapps/workshop/content/602960/2559634234" "$SRV/LocalMods/LuaCsForBarotrauma"
ln -sfn "$MOD" "$SRV/LocalMods/TSM-MISSIONS"

# 容器内核没有 IPv6，游戏网络库要开 IPv6 套接字；用 LD_PRELOAD 垫片转成 IPv4
mkdir -p "$TOOLS"
gcc -O2 -shared -fPIC -o "$TOOLS/v6shim.so" "$HERE/v6shim.c" -ldl
install -m 755 "$HERE/server.py" "$TOOLS/server.py"

# 首次启动会生成 config_player.xml；这里直接写好启用列表（LuaCs 在 TSM 上方）
if [ ! -f "$SRV/config_player.xml" ]; then
  (cd "$SRV" && LD_PRELOAD="$TOOLS/v6shim.so" timeout 40 script -qfc ./DedicatedServer /dev/null >/dev/null 2>&1) || true
fi
python3 - "$SRV/config_player.xml" <<'PY'
import re, sys
p = sys.argv[1]; s = open(p, encoding='utf-8-sig').read()
pk = '''<regularpackages>
      <package path="LocalMods/LuaCsForBarotrauma/filelist.xml" />
      <package path="LocalMods/TSM-MISSIONS/filelist.xml" />
    </regularpackages>'''
s = re.sub(r'<regularpackages\s*/>|<regularpackages>.*?</regularpackages>', pk, s, flags=re.S)
open(p, 'w', encoding='utf-8').write(s)
PY
echo "Barotrauma 服务端已就绪：$SRV"
