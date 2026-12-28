"""Stands in for Axel Keys: answers AxelKeys.Query.v1 and sends AxelKeys.Event.v1 numbers.

    python tools/fake_axel.py 1 2 3 4 --every 2      # these corrections, 2 s apart, then 12 (closed)
    python tools/fake_axel.py --secs 60              # only answers "on" for a minute
"""
import argparse
import ctypes
import time
from ctypes import wintypes as w

u = ctypes.windll.user32
u.DefWindowProcW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM]
u.DefWindowProcW.restype = ctypes.c_ssize_t
u.PostMessageW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM]
u.CreateWindowExW.argtypes = [w.DWORD, w.LPCWSTR, w.LPCWSTR, w.DWORD] + [ctypes.c_int] * 4 + [w.HWND, w.HMENU, w.HINSTANCE, w.LPVOID]
u.CreateWindowExW.restype = w.HWND
PROC = ctypes.WINFUNCTYPE(ctypes.c_ssize_t, w.HWND, w.UINT, w.WPARAM, w.LPARAM)


class WNDCLASS(ctypes.Structure):
    _fields_ = [("style", w.UINT), ("proc", PROC), ("a", ctypes.c_int), ("b", ctypes.c_int), ("inst", w.HINSTANCE), ("icon", w.HICON),
                ("cursor", w.HANDLE), ("brush", w.HBRUSH), ("menu", w.LPCWSTR), ("name", w.LPCWSTR)]


p = argparse.ArgumentParser()
p.add_argument("numbers", nargs="*", type=int)
p.add_argument("--every", type=float, default=2)
p.add_argument("--secs", type=float, default=0)
p.add_argument("--answer", type=int, default=10)
a = p.parse_args()
EVENT, QUERY = u.RegisterWindowMessageW("AxelKeys.Event.v1"), u.RegisterWindowMessageW("AxelKeys.Query.v1")


def send(n):
    u.PostMessageW(0xFFFF, EVENT, n, 0)
    print("sent", n, flush=True)


@PROC
def proc(h, m, wp, lp):
    if m == QUERY:
        print("asked", flush=True)
        send(a.answer)
        return 0
    return u.DefWindowProcW(h, m, wp, lp)


u.RegisterClassW(ctypes.byref(WNDCLASS(proc=proc, name="FakeAxelKeys")))
# never shown: a broadcast reaches it all the same
u.CreateWindowExW(0, "FakeAxelKeys", "Fake Axel Keys", 0, 0, 0, 0, 0, None, None, None, None)
send(a.answer)
start, todo, msg = time.time(), list(a.numbers), w.MSG()
end = start + max(a.secs, a.every * (len(todo) + 1))
due = start + a.every
while time.time() < end:
    while u.PeekMessageW(ctypes.byref(msg), None, 0, 0, 1):
        u.DispatchMessageW(ctypes.byref(msg))
    if todo and time.time() >= due:
        send(todo.pop(0))
        due += a.every
    time.sleep(0.02)
send(12)
