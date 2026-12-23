"""Calculates the word error rate (WER) of a transcript against a reference text written by a person.

Usage: python wer.py <reference.txt> <transcript.txt> [<transcript2.txt> ...]
The first line and the speaker lines are removed from the reference, the heading, timestamps and speaker names
from the transcript, and punctuation and capital letters from both.
"""
import re
import sys


def main():
    reference = normalize(strip_speaker_lines(read(sys.argv[1])))
    if not reference:
        sys.exit("The reference has no words after its first line, which is taken as a heading.")
    for path in sys.argv[2:]:
        hypothesis = normalize(speech_of(read(path)))
        errors, counts = word_error_rate(reference, hypothesis)
        print(f"{path}: WER {errors / len(reference) * 100:.1f} % "
              f"(viitteessä {len(reference)} sanaa, tulosteessa {len(hypothesis)}; "
              f"korvattu {counts['sub']}, poistettu {counts['del']}, lisätty {counts['ins']})")


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return f.read()


def strip_speaker_lines(text):
    lines = text.splitlines()[1:]
    kept = [l for l in lines if not re.match(r"^(Puhuja \d+.*|[A-ZÅÄÖ][a-zåäö]+:)\s*$", l.strip())]
    return "\n".join(kept)


def speech_of(transcript):
    """The spoken words of an app transcript, without its heading and the "[hh:mm:ss] Name:" labels.

    A text without such labels is returned as it is.
    """
    label = re.compile(r"^\[\d\d:\d\d:\d\d\] [^:\n]+:", flags=re.M)
    first = label.search(transcript)
    return label.sub("", transcript[first.start():]) if first else transcript


def normalize(text):
    text = text.lower().replace("\u00a0", " ")
    text = re.sub(r"\[.*?\]", " ", text)
    text = re.sub(r"[^a-zåäö0-9 ]+", " ", text)
    return text.split()


def word_error_rate(ref, hyp):
    """Levenshtein distance at word level; returns the number of errors and their breakdown."""
    prev = [(j, {"sub": 0, "del": 0, "ins": j}) for j in range(len(hyp) + 1)]
    for i in range(1, len(ref) + 1):
        cur = [(i, {"sub": 0, "del": i, "ins": 0})]
        for j in range(1, len(hyp) + 1):
            if ref[i - 1] == hyp[j - 1]:
                cur.append(prev[j - 1])
                continue
            options = [
                (prev[j - 1][0] + 1, prev[j - 1][1], "sub"),
                (prev[j][0] + 1, prev[j][1], "del"),
                (cur[j - 1][0] + 1, cur[j - 1][1], "ins"),
            ]
            cost, counts, kind = min(options, key=lambda o: o[0])
            counts = dict(counts)
            counts[kind] += 1
            cur.append((cost, counts))
        prev = cur
    return prev[-1]


if __name__ == "__main__":
    main()
