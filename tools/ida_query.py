"""Call the local IDA MCP server over its SSE transport (analysis only).

The helper is deliberately restricted to read-only analysis tools plus the
IDB session lifecycle, so an accidental call cannot patch the database.
"""
import argparse
import http.client
import json
import sys
from pathlib import Path

ALLOWED_TOOLS = {
    "server_health", "server_warmup", "decompile", "disasm", "lookup_funcs",
    "int_convert", "xrefs_to", "xrefs_to_field", "callees", "find",
    "find_regex", "search_text", "search_structs", "get_bytes", "get_int",
    "get_string", "get_global_value", "list_tools", "list_funcs",
    "func_query", "entity_query", "xref_query", "basic_blocks",
    "insn_query", "func_profile", "analyze_function", "analyze_component",
    "trace_data_flow", "callgraph", "survey_binary", "type_query",
    "type_inspect", "read_struct", "idb_open", "idb_list", "idb_close",
}


def call(port, tool, arguments, timeout):
    stream = http.client.HTTPConnection("127.0.0.1", port, timeout=timeout)
    stream.request("GET", "/sse", headers={"Accept": "text/event-stream"})
    response = stream.getresponse()
    if response.status != 200:
        raise RuntimeError(f"SSE status {response.status}")
    response.readline()
    endpoint = response.readline().decode().strip()[6:]

    def send(obj):
        connection = http.client.HTTPConnection("127.0.0.1", port, timeout=timeout)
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

    send({"jsonrpc": "2.0", "id": 1, "method": "initialize",
          "params": {"protocolVersion": "2024-11-05", "capabilities": {},
                     "clientInfo": {"name": "native85-analysis", "version": "1"}}})
    receive(1)
    send({"jsonrpc": "2.0", "method": "notifications/initialized", "params": {}})
    if tool == "list_tools":
        send({"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}})
    else:
        send({"jsonrpc": "2.0", "id": 2, "method": "tools/call",
              "params": {"name": tool, "arguments": arguments}})
    result = receive(2)
    response.close()
    stream.close()
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("tool")
    parser.add_argument("arguments", nargs="?", default="{}")
    parser.add_argument("--args-file", help="Read the arguments JSON from a file")
    parser.add_argument("--output", help="Write the result body to a file")
    parser.add_argument("--port", type=int, default=13337)
    parser.add_argument("--timeout", type=float, default=300)
    args = parser.parse_args()
    if args.tool not in ALLOWED_TOOLS:
        raise ValueError("This helper is restricted to analysis and IDB-session tools")

    arguments = json.loads(Path(args.args_file).read_text(encoding="utf-8")) \
        if args.args_file else json.loads(args.arguments)

    result = call(args.port, args.tool, arguments, args.timeout)
    data = result.get("result", {}).get("structuredContent")
    if data is None:
        data = result
    text = data.get("code") if isinstance(data, dict) else None
    if text is None:
        text = json.dumps(data, ensure_ascii=False, indent=2)
    if args.output:
        Path(args.output).write_text(text, encoding="utf-8")
        print(f"wrote {args.output} ({len(text)} chars)")
    else:
        print(text)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
