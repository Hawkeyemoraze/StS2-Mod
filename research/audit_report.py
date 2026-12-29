from pathlib import Path
from urllib.parse import urlparse, parse_qs
import re

root = Path(__file__).resolve().parents[1]
report = root / "sts2-community-feature-report.md"
text = report.read_text(encoding="utf-8")
lines = text.splitlines()

words = re.findall(r"\b[\w’'-]+\b", re.sub(r"\[\[\^\d+\^\]\]\([^)]*\)", "", text))
print(f"Approximate word count: {len(words)}")

citations = re.findall(r"\[\[\^(\d+)\^\]\]\((kimi-cite://web\?[^)]+) \"citation\"\)", text)
print(f"Citations: {len(citations)}; unique source IDs: {len(set(i for i, _ in citations))}")
ids = [int(i) for i, _ in citations]
print("Source IDs:", sorted(set(ids)))
errors = []
source_urls = {}
for source_id, link in citations:
    parsed = urlparse(link)
    params = parse_qs(parsed.query)
    if parsed.scheme != "kimi-cite" or parsed.netloc != "web":
        errors.append(f"Bad citation target for ID {source_id}")
    if "url" not in params:
        errors.append(f"Missing source URL for ID {source_id}")
        continue
    source_url = params["url"][0]
    if not source_url.startswith("https://"):
        errors.append(f"Non-HTTPS source for ID {source_id}")
    if source_id in source_urls and source_urls[source_id] != source_url:
        errors.append(f"Source ID {source_id} changed URL")
    source_urls[source_id] = source_url
    if "text" in params and len(params["text"][0]) > 400:
        errors.append(f"Snippet too long for ID {source_id}")

for match in re.finditer(r"!\[[^]]*\]\(([^)]+)\)", text):
    image = root / match.group(1)
    if not image.is_file():
        errors.append(f"Missing image: {image}")
    else:
        print(f"Image OK: {image.name} ({image.stat().st_size} bytes)")

# Audit prose paragraphs, excluding metadata, tables, headings, images, and figure caption.
paragraphs = []
current = []
for line in lines + [""]:
    if not line.strip():
        if current:
            paragraphs.append("\n".join(current))
            current = []
        continue
    if line.startswith(("#", "|", "![", "*The chart", "**Research date", "**Target baseline", "**Scope")):
        if current:
            paragraphs.append("\n".join(current))
            current = []
        continue
    current.append(line)

short = []
for p in paragraphs:
    plain = re.sub(r"\[\[\^\d+\^\]\]\([^)]*\)", "", p)
    count = len(re.findall(r"\b[\w’'-]+\b", plain))
    if count < 100:
        short.append((count, plain[:100]))
print(f"Prose paragraphs: {len(paragraphs)}; below 100 words: {len(short)}")
for count, preview in short:
    print(f"  {count}: {preview}")

# Every numbered subsection should contain at least two prose paragraphs.
section_counts = {}
current_heading = None
for line in lines:
    if line.startswith("### "):
        current_heading = line
        section_counts[current_heading] = 0
    elif line.startswith("## ") and not line.startswith("### "):
        current_heading = None
    elif current_heading and line.strip() and not line.startswith(("|", "#", "!")):
        # Count paragraph starts only; continuation lines are absent in this report.
        section_counts[current_heading] += 1
print("Subsection paragraph counts:")
for heading, count in section_counts.items():
    print(f"  {count}: {heading}")
    if count < 2:
        errors.append(f"Subsection has fewer than two paragraphs: {heading}")

if re.search(r"^##+\s+(References?|Sources?)\s*$", text, re.M | re.I):
    errors.append("Forbidden end references section found")

if errors:
    print("AUDIT ERRORS:")
    for error in errors:
        print(" -", error)
    raise SystemExit(1)
print("Structural and citation audit passed.")
