"""Forced alignment of a verse's syllables to a vocal recording, run by Wordrum (DesktopVocalAligner).

wav2vec2 (torchaudio WAV2VEC2_ASR_BASE_960H, English letters; the model downloads on first use, about 360 MB)
and a CTC Viterbi alignment. Each syllable starts where its first letter does.

Reads a JSON request on stdin:
  {"audio": "vocals.wav", "from": 0.0, "to": 40.0,
   "lines": [[["ain't"], ["hard"], ["to", "tell"]], ...],   lines of words, each word its syllables' spellings
   "first": [3, 4, 5], "last": [10, 11, 12],                candidate first and last lines (indexes into lines)
   "anchors": [[4, 0, 12.34], ...],                          fixed syllables: line, syllable in it, seconds (optional)
   "anchor_tolerance": 0.1,                                  how far from its time an anchor's first letter may start
   "letter_bonus": 1.5,                                      reward per letter when comparing line ranges (optional)
   "wildcard_penalty": 1.0,                                  wildcard before the lines; null turns it off (optional)
   "emission_cache": "emission.pt"}                          the model's output: loaded if there, else saved (optional)
For every candidate pair (first <= last) the lines from first to last are aligned to the audio between from and to,
and the pair whose alignment is most likely, plus a small reward per letter, wins: lines the vocal doesn't hold cost
far more than the reward, and lines it holds but were left out lose it. Without "first"/"last", all the lines are
aligned. An anchor's syllable starts within anchor_tolerance of its time, so a mistake elsewhere can't pull syllables
across it; anchors that can't all be kept (too many letters between two of them) are dropped, latest first.

Writes {"first": f, "last": l, "starts": [...], "ends": [...], "doubtful": [...], "score": s} on stdout: one start, end and
"worth checking" flag per syllable
of lines f..l (seconds, null where nothing alignable was found), and the winning alignment's log probability.
"""
import json
import math
import os
import sys

import soundfile as sf
import torch
import torchaudio
from torchaudio.pipelines import WAV2VEC2_ASR_BASE_960H as BUNDLE

# How much less likely than the best letter the wildcard is at each frame (log probability); None turns it off.
WILDCARD_PENALTY = 1.0

# How far from its time (seconds) an anchored syllable's first letter may start: hand timing and the model's letter
# starts differ by a few tens of milliseconds, and holding the letter exactly can drag its neighbours.
ANCHOR_TOLERANCE = 0.1

# A syllable scoring at least this (see "doubtful" below) is flagged for checking by ear: about 5% of them.
DOUBT_THRESHOLD = -0.1

# Scores below this mean the letters didn't fit in the frames at all.
IMPOSSIBLE = -1e29


def is_placeholder(word):
    """A word in square brackets ("[censored]", "[ad-lib]") stands for something that isn't sung as written."""
    text = "".join(word).strip()
    return text.startswith("[") and text.endswith("]")


def tokens_for(lines, index):
    """Letter tokens for these lines with '|' between words, and which syllable (counted across the lines) each is.
    With a wildcard ('*' in index) the tokens start with it, so singing before the lines that isn't in the lyrics has
    somewhere to go. A placeholder word is a wildcard too (something is sung there, not as written), which gives its
    first syllable a time; without a wildcard it gives no letters and its syllables are left for the app to spread out."""
    tokens, owner = [], []
    if "*" in index:
        tokens.append(index["*"])
        owner.append(None)
    syllable = 0
    first_word = True
    for line in lines:
        for word in line:
            if is_placeholder(word):
                if "*" in index:
                    if not first_word:
                        tokens.append(index["|"])
                        owner.append(None)
                    first_word = False
                    tokens.append(index["*"])
                    owner.append(syllable)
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
    full transcript. Anchors are (token, first frame, last frame): that token must start within those frames."""

    NEG = -1e30

    def __init__(self, emission, tokens, anchors=()):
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
        # Per frame, the states allowed: before an anchor's window nothing from its token on; after it, nothing before.
        low = torch.zeros(frames, dtype=torch.long)
        high = torch.full((frames,), states - 1, dtype=torch.long)
        for token, first, last in anchors:
            state = 2 * token + 1
            high[:first] = torch.clamp(high[:first], max=state - 1)
            low[last + 1:] = torch.clamp(low[last + 1:], min=state)
        positions = torch.arange(states)
        v = torch.full((states,), self.NEG)
        v[0] = scores[0, 0]
        if states > 1:
            v[1] = scores[0, 1]
        v = torch.where((positions < low[0]) | (positions > high[0]), self.NEG, v)
        back = torch.zeros((frames, states), dtype=torch.int8)
        for t in range(1, frames):
            one = torch.cat([neg1, v[:-1]])
            two = torch.where(skip, torch.cat([neg2, v[:-2]]), self.NEG)
            best, arg = torch.stack([v, one, two]).max(0)
            v = best + scores[t]
            if anchors:
                v = torch.where((positions < low[t]) | (positions > high[t]), self.NEG, v)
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


def anchor_tokens(anchors, first_line, tokens, owner, counts, frame_of, frames, tolerance):
    """The anchors for the transcript of lines from first_line: (token, first frame, last frame) for each anchor's
    first letter, in order. Anchors on syllables without letters or outside the audio are dropped, and so are ones
    that would leave too few frames for the letters between them and the anchor before (the later one goes)."""
    base = sum(counts[:first_line])
    first_token = {}
    for i, who in enumerate(owner):
        if who is not None and who not in first_token:
            first_token[who] = i
    kept = []
    for line, syllable, seconds in sorted(anchors, key=lambda a: a[2]):
        if line < first_line or line >= len(counts):
            continue
        token = first_token.get(sum(counts[:line]) + syllable - base)
        frame = frame_of(seconds)
        if token is None or frame < 0 or frame >= frames:
            continue
        start, end = max(0, frame - tolerance), min(frames - 1, frame + tolerance)
        before, earliest = (kept[-1][0], kept[-1][1]) if kept else (0, 0)
        if kept and token <= before:
            continue
        # Each token takes a frame, and a repeated letter a blank between: the fewest frames the letters before need.
        need = sum(1 + (k > 0 and tokens[k] == tokens[k - 1]) for k in range(before, token))
        if earliest + need > end:
            continue
        kept.append((token, max(start, earliest + need), end))
    return kept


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
    anchors = request.get("anchors") or []
    counts = [sum(len(word) for word in line) for line in lines]

    def frame_of(seconds):
        return int(round((seconds - request["from"]) / seconds_per_frame))

    # Every letter costs probability even when it is sung (the model is rarely certain), so the raw score always
    # prefers fewer lines. A small reward per letter offsets that: on the user's verses a sung line cost about 1 per
    # letter and a line that isn't there about 17; tuned on 27 of them, 1–1.5 got the last line right in 21–22.
    bonus = float(request.get("letter_bonus", 1.5))
    # One Viterbi pass per candidate first line, over the longest transcript, scores every candidate last line at
    # once: the best path through the first k letters over all the frames is in its last row. Anchors limit where
    # their letters may start; a last line before an anchored syllable can't be reached and is skipped.
    tolerance = int(round(float(request.get("anchor_tolerance", ANCHOR_TOLERANCE)) / seconds_per_frame))

    def search(use_anchors):
        found = None
        pairs = []
        for f in firsts:
            ends = [l for l in lasts if f <= l < len(lines)]
            if f < 0 or not ends:
                continue
            tokens, owner, _ = tokens_for(lines[f:max(ends) + 1], index)
            if not tokens:
                continue
            fixed = anchor_tokens(anchors, f, tokens, owner, counts, frame_of, frames, tolerance) if use_anchors else []
            table = PrefixViterbi(emission[0], tokens, fixed)
            for l in ends:
                k = len(tokens_for(lines[f:l + 1], index)[0])
                if k == 0 or k > frames or any(token >= k for token, _, _ in fixed):
                    continue
                score = table.score(k)
                if score < IMPOSSIBLE:
                    continue
                pairs.append([f, l, score, k])
                if found is None or score + bonus * k > found[0] + bonus * found[3]:
                    found = (score, f, l, k, table, owner)
        return found, pairs

    best, pair_scores = search(True)
    if best is None and anchors:
        best, pair_scores = search(False)  # the anchors can't be kept together: align as if there were none

    if best is None:
        count = tokens_for(lines[firsts[0]:lasts[-1] + 1], index)[2]
        json.dump({"first": firsts[0], "last": lasts[-1], "starts": [None] * count, "ends": [None] * count, "score": None}, sys.stdout)
        return

    score, f, l, k, table, owner = best
    aligned, scores = table.path(k)
    count = tokens_for(lines[f:l + 1], index)[2]
    starts, ends = [None] * count, [None] * count
    # How sure the model is of each syllable: the mean probability of its letters over the frames they hold, and how
    # far (log probability) they are below the likeliest letter there; a letter forced onto sound that's something
    # else scores low on both.
    best_letter = emission[0, :, 1:len(labels)].max(dim=-1).values
    sums = [[0.0, 0.0, 0] for _ in range(count)]
    spans = torchaudio.functional.merge_tokens(aligned[0], scores[0].exp())
    for span, who in zip(spans, owner[:k]):
        if who is None:
            continue
        a = request["from"] + span.start * seconds_per_frame
        b = request["from"] + span.end * seconds_per_frame
        if starts[who] is None:
            starts[who] = a
        ends[who] = b
        logp = emission[0, span.start:span.end, span.token]
        sums[who][0] += float(logp.exp().sum())
        sums[who][1] += float((logp - best_letter[span.start:span.end]).sum())
        sums[who][2] += span.end - span.start
    probability = [s[0] / s[2] if s[2] else None for s in sums]
    margin = [s[1] / s[2] if s[2] else None for s in sums]
    # Doubtful: letters the model barely hears, on a syllable stretched past the verse's usual length (a mistake drags
    # syllables over sound that isn't theirs), or no time at all. On 27 of the user's verses this flags 5% of
    # syllables and catches a third of those more than 150 ms out (half of those more than 300 ms out); one flagged
    # syllable in three is wrong, against one in twenty overall.
    lengths = sorted(e - s for s, e in zip(starts, ends) if s is not None and e is not None)
    usual = max(lengths[len(lengths) // 2], 1e-3) if lengths else 1.0
    doubtful = []
    for s, e, p in zip(starts, ends, probability):
        if s is None or e is None or p is None:
            doubtful.append(True)
        else:
            doubtful.append(-4 * p + math.log(max(e - s, 1e-3) / usual) >= DOUBT_THRESHOLD)
    json.dump({"first": f, "last": l, "starts": starts, "ends": ends, "score": score,
               "probability": probability, "margin": margin, "doubtful": doubtful,
               "start": request["from"], "pairs": pair_scores}, sys.stdout)


if __name__ == "__main__":
    main()
