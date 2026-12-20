#!/usr/bin/env python3
"""Turn whole-number decimals back into integers in MCP tool calls (914.0 -> 914).

Warp sends every number as a decimal and repairs it only when the tool's schema says "integer". Uno's app tools are
called through the generic uno_execute_tool, so the repair never happens and Uno rejects the value.
"""
import json
import sys


def fix(value):
    if isinstance(value, float) and value.is_integer():
        return int(value)
    if isinstance(value, list):
        return [fix(v) for v in value]
    if isinstance(value, dict):
        return {k: fix(v) for k, v in value.items()}
    return value


for line in sys.stdin:
    try:
        message = json.loads(line)
        if isinstance(message, dict) and message.get("method") == "tools/call":
            message["params"]["arguments"] = fix(message["params"].get("arguments", {}))
            line = json.dumps(message, ensure_ascii=False, separators=(",", ":")) + "\n"
    except (ValueError, KeyError, TypeError, OverflowError):
        pass  # not ours to judge: pass it through unchanged
    sys.stdout.write(line)
    sys.stdout.flush()
