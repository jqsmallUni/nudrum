"""Forced alignment of a verse's syllables to a vocal recording, run by Wordrum (DesktopVocalAligner).

wav2vec2 (torchaudio WAV2VEC2_ASR_BASE_960H, English letters; the model downloads on first use, about 360 MB)
aligned with torchaudio.functional.forced_align. Each syllable starts where its first letter does.

Reads a JSON request on stdin:
  {"audio": "vocals.wav", "from": 0.0, "to": 40.0,
   "lines": [[["ain't"], ["hard"], ["to", "tell"]], ...],   lines of words, each word its syllables' spellings
   "first": [3, 4, 5], "last": [10, 11, 12],                candidate first and last lines (indexes into lines)
   "starts": [0.0, 0.25, ...],                               candidate times the verse starts (seconds, optional)
   "letter_bonus": 1.5,                                      reward per letter when comparing line ranges (optional)
   "wildcard_penalty": 1.0,                                  wildcard before the lines; null turns it off (optional)
   "emission_cache": "emission.pt"}                          the model's output: loaded if there, else saved (optional)
For every candidate pair (first <= last) the lines from first to last are aligned to the audio between from and to,
and the pair whose alignment is most likely, plus a small reward per letter, wins: lines the vocal doesn't hold cost
far more than the reward, and lines it holds but were left out lose it. Without "first"/"last", all the lines are aligned. Then each candidate start is tried with
the audio before it counted as silence, and the most likely start wins (the window start is always a candidate).

Writes {"first": f, "last": l, "starts": [...], "ends": [...], "score": s} on stdout: one start and end per syllable
of lines f..l (seconds, null where nothing alignable was found), and the winning alignment's log probability.
"""
import json
import os
import sys

import soundfile as sf
import torch
import torchaudio
from torchaudio.pipelines import WAV2VEC2_ASR_BASE_960H as BUNDLE

# How much less likely than the best letter the wildcard is at each frame (log probability); None turns it off.
WILDCARD_PENALTY = 1.0


def is_placeholder(word):
    """A word in square brackets ("[censored]", "[ad-lib]") stands for something that isn't sung as written."""
    text = "".join(word).strip()
    return text.startswith("[") and text.endswith("]")


def tokens_for(lines, index):
    """Letter tokens for these lines with '|' between words, and which syllable (counted across the lines) each is.
    With a wildcard ('*' in index) the tokens start with it, so singing before the lines that isn't in the lyrics has
    somewhere to go. Placeholder words give no letters: their syllables are left for the app to spread out."""
    tokens, owner = [], []
    if "*" in index:
        tokens.append(index["*"])
        owner.append(None)
    syllable = 0
    first_word = True
    for line in lines:
        for word in line:
            if is_placeholder(word):
                syllable += len(word)
                continue
            if not first_word:
                tokens.append(index["|"])
                owner.append(None)
            first_word = False
            for piece in word:
                for ch in piece.upper():
                    if ch in index and ch not in "-|*":
                        tokens.append(index[ch])
                        owner.append(syllable)
                syllable += 1
    return tokens, owner, syllable


class PrefixViterbi:
    """CTC Viterbi over one transcript (blank = 0), keeping the whole last row, so the best alignment of any prefix of
    the transcript over all the frames can be read off and traced back. Matches torchaudio's forced_align for the
    full transcript."""

    NEG = -1e30

    def __init__(self, emission, tokens):
        frames = emission.shape[0]
        states = 2 * len(tokens) + 1
        ext = torch.zeros(states, dtype=torch.long)
        ext[1::2] = torch.tensor(tokens, dtype=torch.long)
        # A token may follow the token before last directly (skipping the blank) unless it's the same letter.
        skip = torch.zeros(states, dtype=torch.bool)
        if len(tokens) > 1:
            skip[3::2] = ext[3::2] != ext[1:-2:2]
        scores = emission[:, ext]  # frames x states
        neg1 = torch.full((1,), self.NEG)
        neg2 = torch.full((2,), self.NEG)
        v = torch.full((states,), self.NEG)
        v[0] = scores[0, 0]
        if states > 1:
            v[1] = scores[0, 1]
        back = torch.zeros((frames, states), dtype=torch.int8)
        for t in range(1, frames):
            one = torch.cat([neg1, v[:-1]])
            two = torch.where(skip, torch.cat([neg2, v[:-2]]), self.NEG)
            best, arg = torch.stack([v, one, two]).max(0)
            v = best + scores[t]
            back[t] = arg.to(torch.int8)
        self.last, self.back, self.ext, self.scores = v, back, ext, scores

    def _end(self, k):
        a, b = 2 * k - 1, 2 * k
        return a if self.last[a] >= self.last[b] else b

    def score(self, k):
        """Log probability of the best alignment of the first k tokens over all the frames."""
        return float(self.last[self._end(k)])

    def path(self, k):
        """(labels, probabilities) per frame for the first k tokens, shaped like forced_align's output."""
        frames = self.back.shape[0]
        state = self._end(k)
        states = torch.zeros(frames, dtype=torch.long)
        for t in range(frames - 1, -1, -1):
            states[t] = state
            state -= int(self.back[t, state])
        labels = self.ext[states].to(torch.int32).unsqueeze(0)
        scores = self.scores[torch.arange(frames), states].unsqueeze(0)
        return labels, scores


def main():
    request = json.load(sys.stdin)
    data, rate = sf.read(request["audio"], dtype="float32", always_2d=True)
    start = max(0, int(request["from"] * rate))
    stop = min(len(data), int(request["to"] * rate))
    wave = torch.from_numpy(data[start:stop].mean(axis=1)).unsqueeze(0)
    wave = torchaudio.functional.resample(wave, rate, BUNDLE.sample_rate)

    labels = BUNDLE.get_labels()
    index = {c: i for i, c in enumerate(labels)}
    # The app's analysis cache: the model's output for this audio and window, saved by an earlier run (or saved here
    # for the next one). An unreadable file is ignored and the model runs.
    cache = request.get("emission_cache")
    emission = None
    if cache and os.path.exists(cache):
        try:
            emission = torch.load(cache)
        except Exception:
            emission = None
    if emission is None:
        model = BUNDLE.get_model()
        with torch.inference_mode():
            emission, _ = model(wave)
            emission = torch.log_softmax(emission, dim=-1)
        if cache:
            torch.save(emission, cache)

    # The wildcard: a symbol that can stand for any singing, scored at each frame as the most likely letter there minus
    # a penalty. Put before the lines, it takes vocals before the verse that aren't in the lyrics (a hook's end, an
    # ad-lib) instead of the verse's first words being stretched over them; the real words still match their own
    # audio better than the wildcard does.
    penalty = request.get("wildcard_penalty", WILDCARD_PENALTY)
    if penalty is not None:
        wildcard = emission[:, :, 1:].max(dim=-1, keepdim=True).values - float(penalty)
        emission = torch.cat([emission, wildcard], dim=-1)
        index["*"] = emission.shape[-1] - 1
    frames = emission.shape[1]
    seconds_per_frame = wave.shape[1] / frames / BUNDLE.sample_rate

    lines = request.get("lines") or [request["words"]]
    firsts = request.get("first") or [0]
    lasts = request.get("last") or [len(lines) - 1]

    # Every letter costs probability even when it is sung (the model is rarely certain), so the raw score always
    # prefers fewer lines. A small reward per letter offsets that: on the user's verses a sung line cost about 1 per
    # letter and a line that isn't there about 17; tuned on 27 of them, 1–1.5 got the last line right in 21–22.
    bonus = float(request.get("letter_bonus", 1.5))
    # One Viterbi pass per candidate first line, over the longest transcript, scores every candidate last line at
    # once: the best path through the first k letters over all the frames is in its last row.
    best = None
    pair_scores = []
    for f in firsts:
        ends = [l for l in lasts if f <= l < len(lines)]
        if f < 0 or not ends:
            continue
        tokens, owner, _ = tokens_for(lines[f:max(ends) + 1], index)
        if not tokens:
            continue
        table = PrefixViterbi(emission[0], tokens)
        for l in ends:
            k = len(tokens_for(lines[f:l + 1], index)[0])
            if k == 0 or k > frames:
                continue
            score = table.score(k)
            pair_scores.append([f, l, score, k])
            if best is None or score + bonus * k > best[0] + bonus * best[3]:
                best = (score, f, l, k, table, tokens, owner)

    if best is not None:
        score, f, l, k, table, tokens, owner = best
        aligned, scores = table.path(k)
        tokens, owner = tokens[:k], owner[:k]
        count = tokens_for(lines[f:l + 1], index)[2]
        best = (score, f, l, tokens, owner, count, aligned, scores)

    if best is None:
        count = tokens_for(lines[firsts[0]:lasts[-1] + 1], index)[2]
        json.dump({"first": firsts[0], "last": lasts[-1], "starts": [None] * count, "ends": [None] * count, "score": None}, sys.stdout)
        return

    score, f, l, tokens, owner, count, aligned, scores = best

    # Where the verse starts: for each candidate start, the audio before it counts as no singing (blank) and the
    # lines are aligned from there. All candidates cover the same frames, so their probabilities compare; vocals
    # before the verse (an ad-lib, the end of a hook) then stop pulling its first syllables early.
    offset = 0
    blank = emission[0, :, 0]
    for t in request.get("starts") or []:
        s = int(round((t - request["from"]) / seconds_per_frame))
        if s <= 0 or frames - s < len(tokens):
            continue
        a, sc = torchaudio.functional.forced_align(emission[:, s:], torch.tensor([tokens], dtype=torch.int32), blank=0)
        candidate = float(blank[:s].sum()) + float(sc[0].sum())
        if candidate > score:
            score, offset, aligned, scores = candidate, s, a, sc

    starts, ends = [None] * count, [None] * count
    spans = torchaudio.functional.merge_tokens(aligned[0], scores[0].exp())
    for span, who in zip(spans, owner):
        if who is None:
            continue
        t0 = request["from"] + (offset + span.start) * seconds_per_frame
        t1 = request["from"] + (offset + span.end) * seconds_per_frame
        if starts[who] is None:
            starts[who] = t0
        ends[who] = t1
    json.dump({"first": f, "last": l, "starts": starts, "ends": ends, "score": score,
               "start": request["from"] + offset * seconds_per_frame, "pairs": pair_scores}, sys.stdout)


if __name__ == "__main__":
    main()
