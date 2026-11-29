# 云端测试服务端

给云端会话用的 Barotrauma 专用服务端环境，用来在不开游戏的情况下验证 mod 能否加载、开局、跑 Lua/C#。

- `setup.sh`：用 SteamCMD 匿名下载专用服务端和 LuaCs 工坊包，把本仓库的 mod 以符号链接放进 `LocalMods`，启用 LuaCs + TSM。
- `v6shim.c`：云端容器内核不支持 IPv6，游戏启动时开 IPv6 套接字会崩溃；这个 LD_PRELOAD 垫片把它透明转成 IPv4。
- `server.py`：在伪终端里运行服务端。往 `/tmp/baro.cmd` 写一行就是在控制台输入一条命令，输出在 `/tmp/baro.log`。

```bash
bash tools/cloud-server/setup.sh
nohup /opt/baro-tools/server.py >/dev/null 2>&1 &
echo start > /tmp/baro.cmd     # 开一局
```

只有服务端。客户端（app 602960）需要拥有游戏的 Steam 账号登录，不能匿名下载。
