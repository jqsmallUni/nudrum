"""Drum transcription with a trained model, for Wordrum's Drums page (Docs/PLAN.md section 7, drum transcription).

Reads a JSON request on stdin: {"audio": "<path to a WAV>", "model": "<model id>"}.
Writes JSON on stdout, as its last line (anything a model prints is sent to stderr): {"hits": [[seconds, "<drum>", strength], ...]}, where <drum> is one of kick, snare, hihat,
tom, cymbal, clap and strength is the model's confidence at the hit (0..1). On a known problem (the model's package
isn't installed, say) it writes {"error": "<message for the user>"} and exits with code 2.

Models are entries in MODELS: a function from a WAV path to that list of hits. To add one (another public model, or
one trained on trap drums), write its function, add it to MODELS, and register its id in Wordrum
(PythonDrumTranscriber in Wordrum.Desktop), with its licence.
"""
import json
import os
import sys
import tempfile

import numpy as np


class UserError(Exception):
    """A problem the user can fix; its message is shown in Wordrum's status line."""


def pick_peaks(activation, threshold, fps, gap_frames=3, window=2):
    """Frames where the activation is at least the threshold and the highest within `window` either side, at least
    `gap_frames` apart. Returns (seconds, height) pairs."""
    peaks = []
    last = -gap_frames - 1
    for f in range(len(activation)):
        v = activation[f]
        if v < threshold:
            continue
        lo, hi = max(0, f - window), min(len(activation), f + window + 1)
        if v < activation[lo:hi].max() or f - last < gap_frames:
            continue
        peaks.append((f / fps, float(v)))
        last = f
    return peaks


# ---------- ADTOF (Zehren et al.), through ADTOF-pytorch ----------
# Its weights are CC BY-NC-SA 4.0: not for commercial use. Wordrum says so on the Drums page.
ADTOF_FPS = 100
ADTOF_CLASSES = ["kick", "snare", "tom", "hihat", "cymbal"]      # its output channels: GM 35, 38, 47, 42, 49
ADTOF_THRESHOLDS = [0.22, 0.24, 0.32, 0.22, 0.30]               # ADTOF's own tuned peak-picking thresholds


def adtof(wav):
    try:
        from adtof_pytorch import transcribe_to_midi
    except ImportError:
        raise UserError(
            "ADTOF isn't installed in Wordrum's Python environment. Install it in PowerShell with: "
            f'& "{sys.executable}" -m pip install librosa pretty_midi git+https://github.com/xavriley/ADTOF-pytorch')
    with tempfile.TemporaryDirectory() as folder:
        activations = transcribe_to_midi(wav, os.path.join(folder, "unused.mid"), fps=ADTOF_FPS,
                                         return_activations=True, device="cpu")
    activations = np.asarray(activations)
    if activations.ndim == 3:
        activations = activations[0]                              # [time, classes]
    if activations.ndim != 2 or activations.shape[1] != len(ADTOF_CLASSES):
        raise UserError(f"ADTOF returned an unexpected shape {activations.shape}; its package may have changed.")
    hits = []
    for c, (drum, threshold) in enumerate(zip(ADTOF_CLASSES, ADTOF_THRESHOLDS)):
        hits += [[t, drum, h] for t, h in pick_peaks(activations[:, c], threshold, ADTOF_FPS)]
    return sorted(hits)


MODELS = {
    "adtof": adtof,
}


def main():
    request = json.loads(sys.stdin.read())
    model = MODELS.get(request.get("model"))
    # Models print progress of their own (ADTOF: "Loading PyTorch weights from ..."); only the answer may go to
    # stdout, so anything else goes to stderr.
    answer = sys.stdout
    sys.stdout = sys.stderr
    try:
        if model is None:
            raise UserError(f"Unknown drum model \"{request.get('model')}\". Known: {', '.join(MODELS)}.")
        hits = model(request["audio"])
    except UserError as e:
        answer.write(json.dumps({"error": str(e)}) + "\n")
        sys.exit(2)
    answer.write(json.dumps({"hits": hits}) + "\n")


if __name__ == "__main__":
    main()
