#!/usr/bin/env python3
"""Reads the registered tray item's menu over com.canonical.dbusmenu, as a tray host does,
prints its labels, and optionally clicks the item with the given label."""
import json
import sys
import time

import dbus

items = json.load(open(sys.argv[1], encoding="utf-8"))
click = sys.argv[2] if len(sys.argv) > 2 else None
if not items:
    sys.exit("FAIL: no tray item registered with the watcher")
bus = dbus.SessionBus()
item = items[-1]
props = dbus.Interface(bus.get_object(item["bus"], item["path"]), dbus.PROPERTIES_IFACE)
menu_path = props.Get("org.kde.StatusNotifierItem", "Menu")
title = props.Get("org.kde.StatusNotifierItem", "Title")
menu = dbus.Interface(bus.get_object(item["bus"], menu_path), "com.canonical.dbusmenu")
_, layout = menu.GetLayout(0, -1, dbus.Array([], signature="s"))


def walk(node, out):
    node_id, node_props, children = node
    label = node_props.get("label")
    if label:
        out.append((int(node_id), str(label).replace("_", ""), bool(node_props.get("enabled", True))))
    for child in children:
        walk(child, out)


entries = []
walk(layout, entries)
print("TRAY title:", str(title))
print("TRAY menu:", " | ".join(label for _, label, _ in entries))
if click:
    match = [e for e in entries if e[1] == click]
    if not match:
        sys.exit(f"FAIL: tray menu has no '{click}' item")
    menu.Event(match[0][0], "clicked", dbus.Int32(0, variant_level=1), dbus.UInt32(int(time.time())))
    print(f"TRAY clicked: {click}")
