"""Resume a cobertura (Cobertura XML) e falha se ficar abaixo do mínimo.

Uso: python coverage_summary.py <diretório-com-resultados> [--min-line 60] [--badge-json badge.json]
Escreve a tabela em $GITHUB_STEP_SUMMARY quando disponível.
Com --badge-json, gera o endpoint JSON do shields.io para o badge de cobertura.
"""
import argparse
import glob
import json
import os
import sys
import xml.etree.ElementTree as ET


def badge_color(line: float) -> str:
    for minimum, color in ((80, "brightgreen"), (70, "green"), (60, "yellowgreen"), (50, "yellow")):
        if line >= minimum:
            return color
    return "red"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("results_dir")
    parser.add_argument("--min-line", type=float, default=0.0)
    parser.add_argument("--badge-json")
    args = parser.parse_args()

    files = glob.glob(os.path.join(args.results_dir, "**", "coverage.cobertura.xml"), recursive=True)
    if not files:
        print("Nenhum coverage.cobertura.xml encontrado", file=sys.stderr)
        return 1

    root = ET.parse(files[0]).getroot()
    line = float(root.get("line-rate")) * 100
    branch = float(root.get("branch-rate")) * 100

    lines = [
        "## Cobertura de testes (.NET)",
        "",
        "| Projeto | Linhas |",
        "|---|---|",
    ]
    for package in root.iter("package"):
        lines.append(f"| {package.get('name')} | {float(package.get('line-rate')) * 100:.1f}% |")
    lines += ["", f"**Total:** linhas {line:.1f}% · ramos {branch:.1f}% (mínimo exigido: {args.min_line:.0f}%)"]

    text = "\n".join(lines)
    print(text)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as handle:
            handle.write(text + "\n")

    if args.badge_json:
        with open(args.badge_json, "w", encoding="utf-8") as handle:
            json.dump(
                {"schemaVersion": 1, "label": "cobertura", "message": f"{line:.0f}%", "color": badge_color(line)},
                handle,
            )

    if line < args.min_line:
        print(f"Cobertura de linhas {line:.1f}% abaixo do mínimo {args.min_line:.0f}%", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
