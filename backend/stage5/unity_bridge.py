"""Select OpenAI for this checkout via the installed MCP for Unity v10 local bridge."""

import json
import os
from pathlib import Path
import socket
import struct
import time


ROOT = Path(__file__).resolve().parents[2]
MENU = "Tools/CLSR Modes/Stage 5 AI Support/OpenAI through the local service"


def bridge_port():
    folder = Path(os.getenv("UNITY_MCP_STATUS_DIR") or Path.home() / ".unity-mcp")
    for path in folder.glob("unity-mcp-status-*.json"):
        try:
            if time.time() - path.stat().st_mtime > 30:
                continue
            state = json.loads(path.read_text(encoding="utf-8-sig"))
            if (isinstance(state, dict) and state.get("project_path") == str(ROOT / "Assets")
                    and state.get("reason") == "ready" and not state.get("reloading")):
                port = state.get("unity_port")
                if type(port) is int and 0 < port <= 65535:
                    return port
        except (OSError, ValueError):
            continue
    raise RuntimeError("Open this CLSR project and start the MCP for Unity stdio bridge.")


def _command(stream, name, **params):
    payload = json.dumps({"type": name, "params": params}).encode()
    stream.write(struct.pack(">Q", len(payload)) + payload)
    stream.flush()
    header = stream.read(8)
    if len(header) != 8:
        raise RuntimeError("Unity closed the bridge before replying.")
    size, = struct.unpack(">Q", header)
    if not 0 < size <= 1_048_576:
        raise RuntimeError("Unexpected Unity response size.")
    reply = json.loads(stream.read(size))
    result = reply.get("result") if isinstance(reply, dict) and reply.get("status") == "success" else None
    if not isinstance(result, dict) or result.get("success") is not True:
        raise RuntimeError(f"Unity did not accept {name}.")
    return result.get("data")


def select_openai():
    port = bridge_port()
    with socket.create_connection(("127.0.0.1", port), timeout=5) as sock, sock.makefile("rwb") as stream:
        if stream.readline(128) != b"WELCOME UNITY-MCP 1 FRAMING=1\n":
            raise RuntimeError("Unexpected Unity bridge handshake.")
        info = _command(stream, "get_project_info")
        if not isinstance(info, dict) or info.get("projectRoot") != str(ROOT):
            raise RuntimeError("The bridge is attached to a different project. No menu selection was made.")
        _command(stream, "execute_menu_item", menuPath=MENU)
    return port


if __name__ == "__main__":
    try:
        port = select_openai()
    except (RuntimeError, OSError, ValueError) as error:
        raise SystemExit(f"Unity bridge failed: {error}") from None
    print(f"Unity bridge on {port} accepted the OpenAI menu command for {ROOT.name}.")
