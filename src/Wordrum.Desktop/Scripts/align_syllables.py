"""Forced alignment of a verse's syllables to a vocal recording, run by Wordrum (DesktopVocalAligner).

wav2vec2 (torchaudio WAV2VEC2_ASR_BASE_960H, English letters; the model downloads on first use, about 360 MB)
aligned with torchaudio.functional.forced_align. Each syllable starts where its first letter does.

Reads a JSON request on stdin:
  {"audio": "vocals.wav", "from": 0.0, "to": 40.0, "words": [["ain't"], ["hard"], ["tell", ...], ...]}
where each word is its list of syllable spellings. Writes {"starts": [...], "ends": [...]} with one time per
syllable in seconds (null where nothing alignable was found), on stdout.
"""
import json
import sys

import soundfile as sf
import torch
import torchaudio
from torchaudio.pipelines import WAV2VEC2_ASR_BASE_960H as BUNDLE


def main():
    request = json.load(sys.stdin)
    data, rate = sf.read(request["audio"], dtype="float32", always_2d=True)
    start = max(0, int(request["from"] * rate))
    stop = min(len(data), int(request["to"] * rate))
    wave = torch.from_numpy(data[start:stop].mean(axis=1)).unsqueeze(0)
    wave = torchaudio.functional.resample(wave, rate, BUNDLE.sample_rate)

    labels = BUNDLE.get_labels()
    index = {c: i for i, c in enumerate(labels)}
    model = BUNDLE.get_model()
    with torch.inference_mode():
        emission, _ = model(wave)
        emission = torch.log_softmax(emission, dim=-1)

    # Tokens: every alignable letter, '|' between words; remember which syllable each letter belongs to.
    tokens, owner = [], []
    syllable = 0
    for w, word in enumerate(request["words"]):
        if w > 0:
            tokens.append(index["|"])
            owner.append(None)
        for piece in word:
            for ch in piece.upper():
                if ch in index and ch not in "-|":
                    tokens.append(index[ch])
                    owner.append(syllable)
            syllable += 1
    count = syllable

    starts, ends = [None] * count, [None] * count
    if tokens and emission.shape[1] >= len(tokens):
        aligned, scores = torchaudio.functional.forced_align(emission, torch.tensor([tokens], dtype=torch.int32), blank=0)
        spans = torchaudio.functional.merge_tokens(aligned[0], scores[0].exp())
        seconds_per_frame = wave.shape[1] / emission.shape[1] / BUNDLE.sample_rate
        for span, who in zip(spans, owner):
            if who is None:
                continue
            t0 = request["from"] + span.start * seconds_per_frame
            t1 = request["from"] + span.end * seconds_per_frame
            if starts[who] is None:
                starts[who] = t0
            ends[who] = t1
    json.dump({"starts": starts, "ends": ends}, sys.stdout)


if __name__ == "__main__":
    main()
