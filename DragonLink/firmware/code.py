"""DragonLink 1.0, USB CDC + HID on a Pico running CircuitPython.

No HID at startup. One bounded action at a time, never a macro queue.
"""

HEX = "0123456789ABCDEF"
KEYS = {
    "A": 4, "B": 5, "D": 7, "E": 8, "F": 9, "J": 13, "M": 16,
    "Q": 20, "R": 21, "S": 22, "T": 23, "V": 25, "W": 26, "X": 27, "Z": 29,
    "1": 30, "2": 31, "3": 32, "4": 33, "ESC": 41, "SPACE": 44,
}
DOC_KEYS = (31, 39, 33, 39)  # 2040
ZERO_K, ZERO_M = bytes(8), bytes(4)
LEFT_ALT = bytes((4, 0, 0, 0, 0, 0, 0, 0))
LEFT_DOWN = bytes((1, 0, 0, 0))
TICK_MASK = (1 << 29) - 1
LEASE = 300


def hexstr(data):
    return "".join(HEX[v >> 4] + HEX[v & 15] for v in data)


def integer(token, lo, hi):
    digits = token[1:] if lo < 0 and token.startswith("-") else token
    if not digits or len(digits) > 9 or not all(c in "0123456789" for c in digits):
        raise ValueError("NUMBER")
    value = int(token)
    if not lo <= value <= hi or str(value) != token:
        raise ValueError("RANGE")
    return value


def keyboard_report(token):
    if token == "-":
        return ZERO_K
    keys = token.split("+")
    if (len(set(keys)) != len(keys) or ("W" in keys and "S" in keys)
            or ("A" in keys and "D" in keys)):
        raise ValueError("KEYS")
    data = bytearray(8)
    idx = 2
    for key in keys:
        if key == "SHIFT":
            data[0] = 2
        elif key in KEYS and idx < 8:
            data[idx] = KEYS[key]
            idx += 1
        else:
            raise ValueError("KEYS")
    if idx == 2:
        raise ValueError("KEYS")
    return bytes(data)


def parse_action(parts):
    ms = integer(parts[4], 20, 2500)
    buttons = integer(parts[6], 0, 2)
    dx = integer(parts[7], -1600, 1600)
    dy = integer(parts[8], -1600, 1600)
    # Keep ALT out of the ordinary chord parser. It only exposes the in-game
    # pointer for a bounded move, then requires a second, explicit authorization.
    if parts[5] == "ALT":
        if ms < 500 or buttons != 1 or max(abs(dx), abs(dy)) < 7:
            raise ValueError("KEYS")
        return ms, LEFT_ALT, buttons, dx, dy
    if parts[5] == "WHEEL":
        if ms < 80 or buttons or dx or not 1 <= abs(dy) <= 6:
            raise ValueError("WHEEL")
        return ms, ZERO_K, 0, 0, dy
    report = keyboard_report(parts[5])
    if report == ZERO_K and not (buttons or dx or dy):
        raise ValueError("EMPTY")
    return ms, report, buttons, dx, dy


class Link:
    def __init__(self, serial, keyboard, mouse, uid, ticks):
        self.serial = serial
        self.keyboard = keyboard
        self.mouse = mouse
        self.uid = hexstr(uid)
        self.ticks = ticks
        self.line = bytearray()
        self.invalid = False
        self.k_dirty = self.m_dirty = False
        self.clear()

    def clear(self):
        self.sid = None
        self.seq = 0
        self.active = False
        self.doc = -1
        self.line = bytearray()
        self.invalid = False

    def send(self, msg):
        data = (msg + "\n").encode()
        if not self.serial.connected or self.serial.write(data) != len(data):
            raise OSError("CDC")

    def release(self):
        # Even a failed down report could have reached the host. Attempt both
        # releases independently. Release the mouse before hiding the pointer.
        if self.m_dirty:
            try:
                self.mouse.send_report(ZERO_M)
                self.m_dirty = False
            except Exception:
                pass
        if self.k_dirty:
            try:
                self.keyboard.send_report(ZERO_K)
                self.k_dirty = False
            except Exception:
                pass
        return not (self.k_dirty or self.m_dirty)

    def stop(self):
        self.clear()
        return self.release()

    def move_frame(self, elapsed):
        if self.frame >= self.frames or elapsed * self.frames < self.frame * self.move_ms:
            return
        # Absolute integer targets avoid accumulated rounding error. Each axis
        # moves by at most 127 units in a single signed HID report.
        self.frame += 1
        x = self.dx * self.frame // self.frames
        y = self.dy * self.frame // self.frames
        if self.buttons:
            self.m_dirty = True
        self.mouse.send_report(bytes((self.buttons, (x - self.x) & 255,
                                       (y - self.y) & 255, 0)))
        self.x, self.y = x, y
        if self.alt and self.frame == self.frames:
            self.moved_at = self.ticks()

    def start(self, ms, report, buttons, dx, dy, probe=False, wheel=0):
        self.alt = report == LEFT_ALT
        self.aimed = self.click_pending = False
        self.moved_at = self.clicked_at = None
        self.ms, self.dx, self.dy = ms, dx, dy
        self.buttons = 0 if self.alt else buttons
        self.move_ms = ms - 400 if self.alt else ms
        self.x = self.y = self.frame = 0
        distance = max(abs(dx), abs(dy))
        self.frames = max((distance + 126) // 127, min(distance, self.move_ms // 8))
        if (buttons and not distance) or (distance and self.doc >= 0):
            self.frames = 1
        self.started = self.renewed = self.ticks()
        self.active = True
        if probe:
            # Exercise both actual HID endpoints with zero state, never a press.
            self.k_dirty = self.m_dirty = True
            self.keyboard.send_report(ZERO_K)
            self.mouse.send_report(ZERO_M)
        elif report != ZERO_K:
            self.k_dirty = True
            self.keyboard.send_report(report)
        if not self.serial.connected:
            raise OSError("DTR")
        if wheel:
            self.mouse.send_report(bytes((0, 0, 0, wheel & 255)))
        elif not self.alt:
            self.move_frame(0)
        if self.doc < 0:
            self.send("DR1 DOWN %s %d" % (self.sid, self.seq))

    def finish(self, reason):
        self.active = False
        if not self.release():
            self.clear()
            self.send("DR1 ERR RELEASE")
            return
        if self.doc >= 0:
            completed = self.doc
            self.doc = completed + 1 if completed < 5 else -1
            self.send("DONE-%d" % completed)
            return
        reply = "DR1 UP %s %d %s" % (self.sid, self.seq, reason)
        if reason != "DONE":
            self.clear()
        self.send(reply)

    def check_time(self):
        now = self.ticks()
        if self.active:
            age = (now - self.started) & TICK_MASK
            if ((now - self.renewed) & TICK_MASK) >= LEASE:
                self.finish("TIMEOUT")
            elif self.alt:
                if age >= self.ms:
                    self.finish("TIMEOUT")
                elif self.clicked_at is not None:
                    if ((now - self.clicked_at) & TICK_MASK) >= 60:
                        self.finish("DONE")
                elif (age > self.ms - 100 or
                      (self.frame < self.frames and age >= 120 + self.move_ms)):
                    self.finish("TIMEOUT")
            elif age >= self.ms:
                # A slow bus must not extend a hold or pretend missing motion
                # was delivered. Never send a burst to catch up after a stall.
                self.finish("DONE" if self.frame == self.frames else "TIMEOUT")
        if self.doc >= 0 and not self.active and ((now - self.armed) & TICK_MASK) >= 5000:
            self.doc = -1

    def alt_motion(self, now):
        age = (now - self.started) & TICK_MASK
        if age < 120 or self.aimed or self.clicked_at is not None:
            return
        if self.frame < self.frames:
            self.move_frame(age - 120)
            return
        # Drain all pending commands before AIM or a button press. This also
        # catches a queued STOP, and prevents pre-AIM partial CLICK messages.
        if self.line or self.invalid or self.serial.in_waiting:
            return
        if self.click_pending:
            self.click()
        elif age >= self.ms - 320 and ((now - self.moved_at) & TICK_MASK) >= 60:
            self.send("DR1 AIM %s %d" % (self.sid, self.seq))
            self.aimed = True

    def click(self):
        if not self.serial.connected:
            self.stop()
            return
        now = self.ticks()
        if (((now - self.started) & TICK_MASK) > self.ms - 100 or
                ((now - self.renewed) & TICK_MASK) >= LEASE):
            self.finish("TIMEOUT")
            return
        self.click_pending = False
        self.m_dirty = True
        self.mouse.send_report(LEFT_DOWN)
        self.clicked_at = self.ticks()

    def document(self, line):
        if self.active:
            self.send("ERROR BUSY")
        elif line == "VKM-CHECK":
            self.clear()
            self.send("VKM-READY")
        elif line == "VKM-DOC-2040":
            self.clear()
            self.doc = 0
            self.armed = self.ticks()
            self.send("VKM-ARMED")
        elif self.doc >= 0 and line == "DOC-%d" % self.doc:
            if self.doc < 4:
                self.start(35, bytes((0, 0, DOC_KEYS[self.doc], 0, 0, 0, 0, 0)), 0, 0, 0)
            else:
                self.start(20, ZERO_K, 0, 16 if self.doc == 4 else -16, 0)
        else:
            self.doc = -1
            self.send("ERROR ORDER")

    def command(self, line):
        if line == "DR1 STOP":
            self.send("DR1 STOPPED" if self.stop() else "DR1 ERR RELEASE")
            return
        if not self.active and (self.k_dirty or self.m_dirty):
            self.send("DR1 ERR RELEASE")
            return
        if line.startswith("VKM-") or line.startswith("DOC-"):
            self.document(line)
            return
        p = line.split(" ")
        if len(p) < 3 or p[0] != "DR1":
            self.send("DR1 ERR FORMAT")
            return
        op, sid = p[1], p[2]
        if op == "HELLO" and len(p) == 3:
            if self.active:
                self.send("DR1 ERR BUSY")
            elif len(sid) != 8 or not all(c in HEX for c in sid):
                self.send("DR1 ERR SID")
            else:
                if sid != self.sid:
                    self.clear()
                    self.sid = sid
                self.send("DR1 READY %s %s 1.0" % (sid, self.uid))
            return
        if sid != self.sid:
            self.send("DR1 ERR SESSION")
            return
        if op == "STATE" and len(p) == 3:
            self.send("DR1 STATE %s %s" % (sid, "BUSY" if self.active else "IDLE"))
            return
        if op == "KEEP" and len(p) == 4:
            if self.active and p[3] == str(self.seq):
                self.renewed = self.ticks()
            return
        if op == "CLICK" and len(p) == 4:
            if self.active and self.alt and self.aimed and p[3] == str(self.seq):
                self.aimed = False
                self.click_pending = True
            else:
                self.send("DR1 ERR CLICK")
            return
        if op == "PROBE" and len(p) == 3:
            if self.active or self.seq:
                self.send("DR1 ERR BUSY")
                return
            self.seq = 1
            self.start(550, ZERO_K, 0, 0, 0, True)
            return
        if op not in ("DO", "PLAN") or len(p) != 9:
            self.send("DR1 ERR FORMAT")
            return
        if self.active:
            self.send("DR1 ERR BUSY")
            return
        try:
            seq = integer(p[3], 1, 999999999)
            ms, report, buttons, dx, dy = parse_action(p)
        except ValueError as exc:
            self.send("DR1 ERR " + str(exc))
            return
        if op == "PLAN":
            suffix = " WHEEL" if p[5] == "WHEEL" else ""
            self.send("DR1 PLAN %s %d %s %d %d %d %d%s" %
                      (sid, seq, hexstr(report), buttons, dx, dy, ms, suffix))
        elif seq != self.seq + 1:
            self.send("DR1 ERR SEQ")
        else:
            self.seq = seq
            if p[5] == "WHEEL":
                self.start(ms, report, 0, 0, 0, wheel=dy)
            else:
                self.start(ms, report, buttons, dx, dy)

    def receive(self, val):
        if val == 10:
            line = bytes(self.line)
            bad = self.invalid
            self.line = bytearray()
            self.invalid = False
            if bad:
                self.send("DR1 ERR FRAME")
            else:
                self.check_time()
                self.command(line.rstrip(b"\r").decode())
        elif len(self.line) >= 96 or (val != 13 and not 32 <= val <= 126):
            self.invalid = True
        elif not self.invalid:
            self.line.append(val)

    def poll(self):
        if not self.serial.connected:
            if self.active or self.sid or self.doc >= 0 or self.line or self.invalid:
                self.clear()
            self.release()
            if self.serial.in_waiting:
                self.serial.reset_input_buffer()
            return
        if not self.active and not self.release():
            # Do not accept a new handshake while a release is uncertain.
            if self.serial.in_waiting:
                self.serial.reset_input_buffer()
                self.send("DR1 ERR RELEASE")
            return
        self.check_time()
        n = min(128, self.serial.in_waiting)
        if n:
            for val in self.serial.read(n) or b"":
                if not self.serial.connected:
                    self.stop()
                    return
                self.receive(val)
        if self.active:
            self.check_time()
            if self.active and self.alt:
                self.alt_motion(self.ticks())
            elif self.active:
                self.move_frame((self.ticks() - self.started) & TICK_MASK)

    def service(self):
        try:
            self.poll()
        except Exception:
            released = self.stop()
            try:
                self.serial.reset_input_buffer()
                self.send("DR1 ERR IO" if released else "DR1 ERR RELEASE")
            except Exception:
                pass


def run():
    import time
    import microcontroller
    import supervisor
    import usb_cdc
    import usb_hid

    supervisor.status_bar.console = False
    serial = usb_cdc.console
    serial.timeout = 0
    serial.write_timeout = 0.025
    keyboard = next(d for d in usb_hid.devices if d.usage_page == 1 and d.usage == 6)
    mouse = next(d for d in usb_hid.devices if d.usage_page == 1 and d.usage == 2)
    link = Link(serial, keyboard, mouse, microcontroller.cpu.uid, supervisor.ticks_ms)
    try:
        while True:
            link.service()
            time.sleep(0.001 if link.active else 0.004)
    finally:
        link.stop()


if __name__ == "__main__":
    run()
