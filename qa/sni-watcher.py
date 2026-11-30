#!/usr/bin/env python3
"""A minimal StatusNotifierWatcher and host: the D-Bus service that GNOME's AppIndicator
extension and KDE Plasma provide for tray icons. It records every item that registers."""
import json
import sys

import dbus
import dbus.mainloop.glib
import dbus.service
from gi.repository import GLib

dbus.mainloop.glib.DBusGMainLoop(set_as_default=True)
OUT = sys.argv[1]
IFACE = "org.kde.StatusNotifierWatcher"


class Watcher(dbus.service.Object):
    def __init__(self, bus):
        self.items = []
        self._name = dbus.service.BusName(IFACE, bus)
        super().__init__(self._name, "/StatusNotifierWatcher")

    def _save(self):
        with open(OUT, "w", encoding="utf-8") as f:
            json.dump(self.items, f)

    @dbus.service.method(IFACE, in_signature="s", out_signature="", sender_keyword="sender")
    def RegisterStatusNotifierItem(self, service, sender=None):
        path = service if service.startswith("/") else "/StatusNotifierItem"
        name = sender if service.startswith("/") else service
        self.items.append({"bus": str(name), "path": str(path)})
        self._save()
        self.StatusNotifierItemRegistered(str(name) + str(path))

    @dbus.service.method(IFACE, in_signature="s", out_signature="")
    def RegisterStatusNotifierHost(self, service):
        pass

    @dbus.service.signal(IFACE, signature="s")
    def StatusNotifierItemRegistered(self, item):
        pass

    @dbus.service.signal(IFACE, signature="")
    def StatusNotifierHostRegistered(self):
        pass

    def _props(self):
        return {
            "RegisteredStatusNotifierItems": dbus.Array([i["bus"] + i["path"] for i in self.items], signature="s"),
            "IsStatusNotifierHostRegistered": dbus.Boolean(True),
            "ProtocolVersion": dbus.Int32(0),
        }

    @dbus.service.method(dbus.PROPERTIES_IFACE, in_signature="ss", out_signature="v")
    def Get(self, interface, prop):
        return self._props()[prop]

    @dbus.service.method(dbus.PROPERTIES_IFACE, in_signature="s", out_signature="a{sv}")
    def GetAll(self, interface):
        return self._props()


bus = dbus.SessionBus()
watcher = Watcher(bus)
watcher._save()
GLib.MainLoop().run()
