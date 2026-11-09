"""Call the local IDA MCP server over its SSE transport (analysis only)."""
import argparse
import http.client
import json
import sys


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("tool")
    parser.add_argument("arguments", nargs="?", default="{}")
    parser.add_argument("--output")
    args = parser.parse_args()
    if args.tool not in {"server_health", "decompile", "disasm", "py_eval", "lookup_funcs", "int_convert", "xrefs_to", "callees", "find", "find_regex", "search_text", "get_bytes", "get_int", "list_tools", "list_funcs", "func_query", "entity_query", "xref_query"}:
        raise ValueError("This helper is restricted to analysis tools")
    stream = http.client.HTTPConnection("127.0.0.1", 13337, timeout=55)
    stream.request("GET", "/sse", headers={"Accept": "text/event-stream"})
    response = stream.getresponse()
    if response.status != 200:
        raise RuntimeError(f"SSE status {response.status}")
    response.readline()
    endpoint = response.readline().decode().strip()[6:]

    def send(obj):
        connection = http.client.HTTPConnection("127.0.0.1", 13337, timeout=55)
        connection.request("POST", endpoint, json.dumps(obj), {"Content-Type": "application/json"})
        result = connection.getresponse()
        result.read()
        connection.close()
        if result.status != 202:
            raise RuntimeError(f"MCP POST status {result.status}")

    def receive(request_id):
        lines = []
        while True:
            raw = response.readline()
            if not raw:
                raise EOFError("IDA SSE disconnected")
            line = raw.decode().rstrip("\r\n")
            if line.startswith("data: "):
                lines.append(line[6:])
            if not line and lines:
                event = json.loads("\n".join(lines))
                lines.clear()
                if event.get("id") == request_id:
                    return event

    send({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2024-11-05", "capabilities": {}, "clientInfo": {"name": "native85-analysis", "version": "1"}}})
    receive(1)
    send({"jsonrpc": "2.0", "method": "notifications/initialized", "params": {}})
    if args.tool == "list_tools":
        send({"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}})
    else:
        send({"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": args.tool, "arguments": json.loads(args.arguments)}})
    result = receive(2)
    data = result.get("result", {}).get("structuredContent")
    if data is None:
        data = result
    text = data.get("code") if isinstance(data, dict) else None
    if text is None:
        text = json.dumps(data, ensure_ascii=False, indent=2)
    if args.output:
        from pathlib import Path
        Path(args.output).write_text(text, encoding="utf-8")
    else:
        print(text)
    response.close()
    stream.close()


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
