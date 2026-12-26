"""Render the built-in reading guide. This module has no access to a personal library."""
import argparse
import re
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
LANES = ("main", "side", "cross")


def describe(run):
    title = run.attrib["title"]
    labels = [node.attrib["title"] for node in run]
    if labels == [title]:
        return title
    if all(re.fullmatch(r"#\d+", s) for s in labels) and len(labels) >= 3:
        seq = [int(s[1:]) for s in labels]
        if seq == list(range(seq[0], seq[-1] + 1)):
            return f"{title} {labels[0]}–{labels[-1][1:]}"
    return title + " " + "、".join(labels)


def render(order):
    count = sum(len(run) for run in order.iter("run") if run.get("review") != "true")
    periods = len(order.findall("stage/period"))
    out = [
        f"# {order.get('title')} 阅读顺序",
        "",
        f"**{len(order)} 个阶段 · {periods} 个时段 · {count} 个阅读节点**",
        "",
        "按表格从上到下阅读。左侧数字是年表中的全局顺序。一个节点通常对应一期，"
        "合刊和部分特刊共用一个节点。回顾指向前面出现过的内容，连读时不会重复打开。",
        "",
        "在阅读器中点「故事树图」或按 **T** 打开年表，选择阶段后点期号。按 **C** 查看当前时段的其他系列，按 **Ctrl + Z** 返回。"
        "例如《难以置信》#22 可以对照《随时变形状》#17–22。沿同系列继续会进入"
        "《黑暗塞伯坦》第 2 回，按指南连读则先读《随时变形状》#17。",
        "",
        "排列依据为署名 TFMEMORY、塞联阵的《IDW Publishing 变形金刚 G1 系列漫画阅读指南》。"
        "这里的阶段名、时段划分和同期关系由项目按图中的并行段落和联动事件归纳。"
        "同期用于对照阅读，不表示故事在同一天发生。项目没有核实这张指南的官方身份。",
        "",
        "## 阶段索引",
        "",
    ]
    for n, stage in enumerate(order, 1):
        name = stage.get("title")
        out.append(f"- [{n:02}　{name}](#{n:02}-{name})")
    seq = 1
    seen = set()
    for n, stage in enumerate(order, 1):
        out.extend(["", f"## {n:02} {stage.get('title')}", "", stage.get("summary"), ""])
        for period in stage:
            out.extend([f"### {period.get('title')}", "",
                        "| 顺序 | 主线 | 支线 | 联动 |", "| --- | --- | --- | --- |"])
            for run in period:
                ids = [node.attrib["id"] for node in run]
                if run.get("review") == "true":
                    if not set(ids).issubset(seen):
                        raise ValueError(f"Unknown review link {ids}")
                    label = "回顾"
                else:
                    if seen.intersection(ids) or len(set(ids)) != len(ids):
                        raise ValueError(f"Duplicate node {ids}")
                    seen.update(ids)
                    label = f"{seq:03}"
                    seq += len(run)
                    if len(run) > 1:
                        label += f"–{seq - 1:03}"
                cells = ["", "", ""]
                cells[LANES.index(run.attrib["lane"])] = describe(run).replace("|", r"\|")
                out.append("| " + " | ".join([label] + cells) + " |")
            out.append("")
        out.append("[回到阶段索引](#阶段索引)")
    return "\n".join(out) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--wiki", type=Path, help="Sync the guide and reader manual to a Wiki checkout")
    parser.add_argument("--check", action="store_true", help="Fail instead of updating stale files")
    args = parser.parse_args()
    rendered = render(ET.parse(ROOT / "guides/default.xml").getroot())
    docs = ROOT / "docs"
    targets = [(docs / "Reading-Order.md", rendered)]
    if args.wiki:
        repo = "https://github.com/frankfan114/IDW-Comic-Reader"
        home = (docs / "Home.md").read_text(encoding="utf-8-sig")
        home = home.replace("](Reading-Order.md", f"]({repo}/wiki/Reading-Order")
        home = home.replace("](../guides/", f"]({repo}/blob/main/guides/")
        targets.extend([(args.wiki / "Reading-Order.md", rendered), (args.wiki / "Home.md", home)])
    for path, content in targets:
        if args.check:
            if not path.is_file() or path.read_text(encoding="utf-8") != content:
                raise SystemExit(f"Out of date: {path}")
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(content.encode("utf-8"))
        print(f"OK {path.name}")


if __name__ == "__main__":
    main()
