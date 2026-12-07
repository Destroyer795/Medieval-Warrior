"""Render the sanctuary's oak impact and strained iron hinges into the combat bank."""
import array
import math
import random
import sys
import wave
from pathlib import Path


def render(destination):
    rate = 44100
    rng = random.Random(901)
    samples = []
    wood_noise = 0
    hinge_phase = 0
    for i in range(rate):
        t = i / rate
        wood_noise += .19 * (rng.uniform(-1, 1) - wood_noise)
        thud = sum(gain * math.sin(math.tau * freq * t) * math.exp(-decay * t)
                   for freq, gain, decay in [(76, .7, 15), (132, .38, 19), (211, .18, 23), (374, .12, 30)])
        thud += 2.4 * wood_noise * math.exp(-40 * t)
        age = max(t - .076, 0)
        hinge_phase += math.tau / rate * (340 + 85 * math.sin(age * 12) + 35 * wood_noise)
        strain = math.sin(hinge_phase) + .33 * math.sin(hinge_phase * 3.02)
        hinge = (.12 + .10 * math.sin(68 * age)) * strain * min(1, age * 16) * math.exp(-6 * age)
        samples.append((thud + hinge) * min(1, t * 750) * min(1, (1 - t) * 35))
    gain = 28500 / max(map(abs, samples))
    with wave.open(str(destination), "wb") as out:
        out.setparams((1, 2, rate, 0, "NONE", "not compressed"))
        out.writeframes(array.array("h", (round(v * gain) for v in samples)).tobytes())


if __name__ == "__main__":
    destination = Path(sys.argv[1])
    render(destination / "keep_impact.wav")

    def render_gate(name, seed, weight, fracture=False):
        rate = 44100
        rng = random.Random(seed)
        length = 1.05 if fracture else .46
        modes = [(71, 1, 12), (117, .72, 17), (196, .38, 23),
                 (311, .21, 33), (482, .09, 44)]
        knocks = [(0, 1.), (.034, .24)]
        if fracture:
            knocks.extend((rng.uniform(.08, .40), rng.uniform(.16, .47)) for _ in range(8))
        filtered = softened = 0
        values = []
        for i in range(round(length * rate)):
            t = i / rate
            raw = rng.uniform(-1, 1)
            filtered += .12 * (raw - filtered)
            softened += .13 * (filtered - softened)
            value = 0
            for start, force in knocks:
                age = t - start
                if age < 0:
                    continue
                body = sum(gain * math.sin(math.tau * freq * weight * age) * math.exp(-damping * age)
                           for freq, gain, damping in modes)
                grain = 2.2 * softened * math.exp(-115 * age)
                value += force * (body + grain) * min(1., age * 640)
            if fracture:
                value += .32 * math.sin(math.tau * 59 * t) * math.exp(-8 * t)
            values.append(value / (1 + abs(value) * .34) * min(1, (length - t) * 40))
        scale = 29800 / max(map(abs, values))
        with wave.open(str(destination / f"{name}.wav"), "wb") as out:
            out.setparams((1, 2, rate, 0, "NONE", "not compressed"))
            out.writeframes(array.array("h", (round(v * scale) for v in values)).tobytes())

    render_gate("gate_wood_0", 2359, 1)
    render_gate("gate_wood_1", 956, .88)
    render_gate("gate_break", 1064, .84, fracture=True)

    def render_opening():
        rate, length = 44100, 1.36
        samples = []
        for frame in range(round(rate * length)):
            t = frame / rate
            value = 0.0
            # Two heavy leaves scrape their hinges at different speeds. Keep
            # the creak in the wood and iron modes instead of adding wind.
            for delay, sweep, pitch in [(0., .79, 186.), (.13, .81, 151.)]:
                age = t - delay
                if 0 < age < sweep:
                    u = age / sweep
                    envelope = math.sin(math.pi * u) ** .7
                    drag = .62 + .38 * math.sin(math.tau * (17 * age + 2 * age * age)) ** 2
                    phase = math.tau * (pitch * age - 72 * age * age + 4 * math.sin(age * 8.3))
                    low = .40 * math.sin(math.tau * (78 * age - 20 * age * age))
                    value += envelope * drag * (low + .24 * math.sin(phase) + .09 * math.sin(2.17 * phase))
                stop = age - sweep
                if stop >= 0:
                    value += .75 * min(1, stop * 780) * sum(
                        amplitude * math.sin(math.tau * frequency * stop) * math.exp(-damping * stop)
                        for frequency, amplitude, damping in [(64, .95, 14), (111, .53, 21), (242, .31, 33)])
            samples.append(value / (1 + .45 * abs(value)) * min(1, (length - t) * 50))
        gain = 29000 / max(map(abs, samples))
        with wave.open(str(destination / "gate_open.wav"), "wb") as out:
            out.setparams((1, 2, rate, 0, "NONE", "not compressed"))
            out.writeframes(array.array("h", (round(sample * gain) for sample in samples)).tobytes())

    render_opening()
