#!/usr/bin/env python3
r"""Gera um catálogo exploratório de CPUs a partir de CSV ou XLSX.

As notas existentes são heurísticas transparentes, não benchmarks nem
recomendações de compra. Dados de preço e compatibilidade nunca são inferidos.
O arquivo de entrada não é alterado; a saída é um CSV normalizado separado.

Exemplo:
    python .\scripts\classificar_cpu.py "Ryzen AM4.xlsx" --plataforma AM4
    python .\scripts\classificar_cpu.py "Familia_AMD_AM5.xlsx" --plataforma AM5 --orcamento 2500
"""

from __future__ import annotations

import argparse
import csv
import math
import posixpath
import re
import sys
import unicodedata
import zipfile
from pathlib import Path
from xml.etree import ElementTree


UNCONFIRMED = "nao_confirmado"
RULE_VERSION = "kopt-cpu-experimental-v2"
MIN_SCORE = 1
MAX_SCORE = 10

ARCHITECTURE_BASES = (
    (re.compile(r"zen\s*5"), 8),
    (re.compile(r"zen\s*4"), 7),
    (re.compile(r"zen\s*3"), 6),
    (re.compile(r"zen\s*2"), 4),
    (re.compile(r"zen\s*\+|zen\s*plus"), 3),
    (re.compile(r"zen"), 3),
)
PRE_ZEN = re.compile(r"bulldozer|piledriver|steamroller|excavator")
L3_ADJUSTMENTS = ((96, 2), (32, 1), (0, 0))
THREAD_ADJUSTMENTS = ((32, 4), (24, 3), (16, 2), (12, 1), (8, 0), (0, -1))
MIN_GAMING_CORES = 6
LOW_CORE_ADJUSTMENT = -1

OUTPUT_COLUMNS = (
    "nome",
    "plataforma_catalogo",
    "arquitetura",
    "nucleos_fisicos",
    "threads",
    "cache_l3_mib",
    "clock_base_ghz",
    "clock_boost_ghz",
    "preco_brl",
    "mercado_preco",
    "fonte_preco",
    "data_preco",
    "orcamento_max_brl",
    "status_orcamento",
    "placa_mae_usuario",
    "bios_usuario",
    "memoria_usuario",
    "refrigeracao_usuario",
    "fonte_usuario",
    "compatibilidade_verificada",
    "observacoes_compatibilidade",
    "nota_jogos_heuristica",
    "calculo_jogos_heuristica",
    "nota_carga_paralela_heuristica",
    "calculo_carga_paralela_heuristica",
    "nota_trabalho_geral",
    "nota_renderizacao",
    "tipo_classificacao",
    "limitacoes",
    "versao_regra",
    "pendencias",
    "arquivo_origem",
    "planilha_origem",
)

ALIASES = {
    "nome": ("nome", "nome_oficial", "name", "modelo", "processador"),
    "arquitetura": ("arquitetura", "architecture", "microarquitetura"),
    "nucleos": ("nucleos_fisicos", "nucleos", "cores", "core_count"),
    "threads": ("threads", "logical_processors"),
    "nucleos_threads": (
        "nucleos_threads",
        "nucleos_e_threads",
        "nucleos_e_logicos",
        "cores_threads",
        "nucleos_threads_total",
    ),
    "l3": ("cache_l3_mib", "l3_mib", "l3_mb", "l3", "cache_l3"),
    "clock": ("clock_base_boost", "clock_base_boost_ghz", "clock"),
    "clock_base": ("clock_base_ghz", "clock_base", "frequencia_base"),
    "clock_boost": ("clock_boost_ghz", "clock_boost", "boost", "frequencia_boost"),
    "platform": ("plataforma_catalogo", "plataforma", "socket"),
    "price": ("preco_brl", "preco", "preco_r", "preco_reais", "price_brl", "price"),
    "market": ("mercado_preco", "mercado", "regiao_preco", "market"),
    "price_source": ("fonte_preco", "url_preco", "fonte", "price_source"),
    "price_date": ("data_preco", "data_consulta_preco", "price_date"),
    "user_motherboard": ("placa_mae_usuario", "placa_mae", "motherboard"),
    "user_bios": ("bios_usuario", "bios", "versao_bios"),
    "user_memory": ("memoria_usuario", "memoria", "memory_type"),
    "user_cooling": ("refrigeracao_usuario", "cooler", "refrigeracao", "cooling"),
    "user_psu": ("fonte_usuario", "fonte_alimentacao", "psu"),
    "compatibility_notes": ("observacoes_compatibilidade", "compatibilidade_obs"),
}

NS_MAIN = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"
NS_REL_DOC = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
NS_REL_PKG = "http://schemas.openxmlformats.org/package/2006/relationships"


def normalize_header(value: object) -> str:
    text = unicodedata.normalize("NFKD", str(value))
    text = "".join(char for char in text if not unicodedata.combining(char))
    return re.sub(r"[^a-z0-9]+", "_", text.lower()).strip("_")


def find_columns(headers: list[str]) -> dict[str, int | None]:
    positions = {normalize_header(value): index for index, value in enumerate(headers)}
    result: dict[str, int | None] = {}
    for field, aliases in ALIASES.items():
        result[field] = next(
            (positions[normalize_header(alias)] for alias in aliases
             if normalize_header(alias) in positions),
            None,
        )
    return result


def parse_number(value: object) -> float | None:
    if value is None:
        return None
    text = str(value).strip()
    normalized = normalize_header(text)
    if not text or normalized.startswith("nao") or normalized in {"n_a", "na", "n"}:
        return None
    match = re.search(r"\d+(?:[.,]\d+)?", text)
    if not match:
        return None
    number = float(match.group(0).replace(",", "."))
    return number if math.isfinite(number) else None


def parse_price(value: object) -> float | None:
    if value is None:
        return None
    text = str(value).strip()
    normalized = normalize_header(text)
    if not text or normalized.startswith("nao") or normalized in {"n_a", "na", "n"}:
        return None
    match = re.search(r"\d[\d.,]*", text)
    if not match:
        return None
    numeric = match.group(0)
    if "," in numeric and "." in numeric:
        if numeric.rfind(",") > numeric.rfind("."):
            numeric = numeric.replace(".", "").replace(",", ".")
        else:
            numeric = numeric.replace(",", "")
    elif "," in numeric:
        numeric = numeric.replace(".", "").replace(",", ".")
    elif re.fullmatch(r"\d{1,3}(?:\.\d{3})+", numeric):
        numeric = numeric.replace(".", "")
    try:
        result = float(numeric)
    except ValueError:
        return None
    return result if math.isfinite(result) else None


def split_cores_threads(value: object) -> tuple[float | None, float | None]:
    if value is None:
        return None, None
    match = re.search(r"(\d+)\s*/\s*(\d+)", str(value))
    if not match:
        return None, None
    return float(match.group(1)), float(match.group(2))


def parse_clocks(value: object) -> tuple[float | None, float | None]:
    if value is None:
        return None, None
    values = re.findall(r"\d+(?:[.,]\d+)?", str(value))
    if len(values) < 2:
        return None, None
    return float(values[0].replace(",", ".")), float(values[1].replace(",", "."))


def architecture_base(value: object) -> tuple[int | None, str]:
    text = "" if value is None else str(value).strip()
    if not text or normalize_header(text).startswith("nao"):
        return None, "arquitetura ausente ou nao confirmada"
    normalized = text.lower()
    for pattern, base in ARCHITECTURE_BASES:
        if pattern.search(normalized):
            return base, text
    if PRE_ZEN.search(normalized):
        return 1, text
    return None, f"arquitetura nao reconhecida: {text}"


def adjustment(value: float, thresholds: tuple[tuple[float, int], ...]) -> int:
    for minimum, amount in thresholds:
        if value >= minimum:
            return amount
    return 0


def bounded_score(value: int) -> int:
    return max(MIN_SCORE, min(MAX_SCORE, value))


def signed(value: int) -> str:
    return f"+ {value}" if value >= 0 else f"- {abs(value)}"


def classify(architecture: object, cores: float | None, threads: float | None,
             l3_mib: float | None) -> dict[str, str]:
    pending: list[str] = []
    base, architecture_info = architecture_base(architecture)
    if base is None:
        pending.append(architecture_info)

    gaming_score = UNCONFIRMED
    gaming_formula = ""
    if base is not None and cores is not None and l3_mib is not None:
        l3_adjustment = adjustment(l3_mib, L3_ADJUSTMENTS)
        core_adjustment = LOW_CORE_ADJUSTMENT if cores < MIN_GAMING_CORES else 0
        raw = base + l3_adjustment + core_adjustment
        gaming_score = str(bounded_score(raw))
        gaming_formula = (
            f"base {base} {signed(l3_adjustment)} L3 {signed(core_adjustment)} "
            f"nucleos = {raw}"
        )
        if raw != int(gaming_score):
            gaming_formula += f" (limitado a {gaming_score})"
    elif base is not None:
        if cores is None:
            pending.append("nucleos ausentes")
        if l3_mib is None:
            pending.append("cache L3 ausente")

    parallel_score = UNCONFIRMED
    parallel_formula = ""
    if base is not None and threads is not None:
        thread_adjustment = adjustment(threads, THREAD_ADJUSTMENTS)
        raw = base + thread_adjustment
        parallel_score = str(bounded_score(raw))
        parallel_formula = f"base {base} {signed(thread_adjustment)} threads = {raw}"
        if raw != int(parallel_score):
            parallel_formula += f" (limitado a {parallel_score})"
    elif base is not None:
        pending.append("threads ausentes")

    return {
        "nota_jogos_heuristica": gaming_score,
        "calculo_jogos_heuristica": gaming_formula,
        "nota_carga_paralela_heuristica": parallel_score,
        "calculo_carga_paralela_heuristica": parallel_formula,
        "nota_trabalho_geral": "nao_classificado",
        "nota_renderizacao": "nao_classificado",
        "versao_regra": RULE_VERSION,
        "pendencias": "; ".join(dict.fromkeys(pending)),
    }


def _cell_column(reference: str) -> int:
    letters = re.match(r"[A-Z]+", reference.upper())
    if not letters:
        raise ValueError(f"referencia de celula XLSX invalida: {reference}")
    index = 0
    for char in letters.group(0):
        index = index * 26 + ord(char) - ord("A") + 1
    return index - 1


def _shared_strings(archive: zipfile.ZipFile) -> list[str]:
    try:
        xml = ElementTree.fromstring(archive.read("xl/sharedStrings.xml"))
    except KeyError:
        return []
    return [
        "".join(node.text or "" for node in item.iter(f"{{{NS_MAIN}}}t"))
        for item in xml.findall(f"{{{NS_MAIN}}}si")
    ]


def _sheet_paths(archive: zipfile.ZipFile) -> list[tuple[str, str]]:
    workbook = ElementTree.fromstring(archive.read("xl/workbook.xml"))
    relationships = ElementTree.fromstring(
        archive.read("xl/_rels/workbook.xml.rels")
    )
    targets = {
        relation.attrib["Id"]: relation.attrib["Target"]
        for relation in relationships.findall(f"{{{NS_REL_PKG}}}Relationship")
    }
    result = []
    for sheet in workbook.findall(f".//{{{NS_MAIN}}}sheet"):
        relation_id = sheet.attrib[f"{{{NS_REL_DOC}}}id"]
        target = targets[relation_id]
        if target.startswith("/"):
            path = target.lstrip("/")
        else:
            path = posixpath.normpath(posixpath.join("xl", target))
        result.append((sheet.attrib["name"], path))
    return result


def _read_sheet_rows(archive: zipfile.ZipFile, sheet_path: str,
                     shared: list[str]) -> list[list[str]]:
    root = ElementTree.fromstring(archive.read(sheet_path))
    rows: list[list[str]] = []
    for row_node in root.findall(f".//{{{NS_MAIN}}}sheetData/{{{NS_MAIN}}}row"):
        cells: dict[int, str] = {}
        for cell in row_node.findall(f"{{{NS_MAIN}}}c"):
            cell_type = cell.attrib.get("t")
            value = cell.find(f"{{{NS_MAIN}}}v")
            if cell_type == "inlineStr":
                text = "".join(
                    node.text or "" for node in cell.iter(f"{{{NS_MAIN}}}t")
                )
            elif value is None:
                text = ""
            elif cell_type == "s":
                text = shared[int(value.text or "0")]
            else:
                text = value.text or ""
            cells[_cell_column(cell.attrib["r"])] = text
        if cells:
            row = [""] * (max(cells) + 1)
            for index, value in cells.items():
                row[index] = value
            rows.append(row)
    return rows


def read_xlsx(path: Path) -> list[tuple[str, list[str], list[list[str]]]]:
    try:
        with zipfile.ZipFile(path) as archive:
            shared = _shared_strings(archive)
            sheets = [
                (name, _read_sheet_rows(archive, sheet_path, shared))
                for name, sheet_path in _sheet_paths(archive)
            ]
    except (zipfile.BadZipFile, KeyError, ElementTree.ParseError) as error:
        raise ValueError(f"nao foi possivel ler o XLSX: {error}") from error

    result = []
    for sheet_name, rows in sheets:
        headers: list[str] | None = None
        records: list[list[str]] = []
        for row in rows:
            if not any(str(value).strip() for value in row):
                continue
            candidate_headers = [str(value).strip() for value in row]
            columns = find_columns(candidate_headers)
            has_header = (
                columns["nome"] is not None
                and columns["arquitetura"] is not None
                and (
                    columns["nucleos_threads"] is not None
                    or (columns["nucleos"] is not None and columns["threads"] is not None)
                )
                and columns["l3"] is not None
            )
            if has_header:
                headers = candidate_headers
                continue
            if headers is not None:
                records.append([str(value) for value in row])
        if headers is not None and records:
            result.append((sheet_name, headers, records))
    return result


def read_csv(path: Path) -> list[tuple[str, list[str], list[list[str]]]]:
    text = path.read_text(encoding="utf-8-sig")
    try:
        dialect = csv.Sniffer().sniff(text[:4096], delimiters=";,\t")
        delimiter = dialect.delimiter
    except csv.Error:
        delimiter = ";"
    reader = csv.reader(text.splitlines(), delimiter=delimiter)
    rows = list(reader)
    if not rows:
        return []
    headers = [str(value).strip() for value in rows[0]]
    return [(path.stem, headers, rows[1:])]


def _value(row: list[str], columns: dict[str, int | None], key: str) -> str:
    index = columns.get(key)
    if index is None or index >= len(row):
        return ""
    return row[index].strip()


def _format_number(value: float | None) -> str:
    if value is None:
        return ""
    return str(int(value)) if value.is_integer() else str(value)


def _budget_status(price: str, budget: float | None) -> str:
    if budget is None:
        return "orcamento_nao_informado"
    parsed_price = parse_price(price)
    if parsed_price is None:
        return "preco_nao_informado"
    return "dentro_orcamento" if parsed_price <= budget else "acima_orcamento"


def normalize_record(row: list[str], columns: dict[str, int | None],
                     source_name: str, sheet_name: str, platform: str,
                     budget: float | None) -> dict[str, str] | None:
    name = _value(row, columns, "nome")
    architecture = _value(row, columns, "arquitetura")
    if not name or normalize_header(name) == "nome":
        return None
    has_core_data = any(
        _value(row, columns, field)
        for field in ("nucleos", "threads", "nucleos_threads", "l3")
    )
    if not has_core_data:
        return None

    cores = parse_number(_value(row, columns, "nucleos"))
    threads = parse_number(_value(row, columns, "threads"))
    if columns.get("nucleos_threads") is not None:
        combined_cores, combined_threads = split_cores_threads(
            _value(row, columns, "nucleos_threads")
        )
        cores = cores if cores is not None else combined_cores
        threads = threads if threads is not None else combined_threads
    base_clock, boost_clock = parse_clocks(_value(row, columns, "clock"))
    if base_clock is None:
        base_clock = parse_number(_value(row, columns, "clock_base"))
    if boost_clock is None:
        boost_clock = parse_number(_value(row, columns, "clock_boost"))
    price = _value(row, columns, "price")
    result = {
        column: "" for column in OUTPUT_COLUMNS
    }
    result.update({
        "nome": name,
        "plataforma_catalogo": (
            _value(row, columns, "platform") or platform or UNCONFIRMED
        ),
        "arquitetura": architecture or UNCONFIRMED,
        "nucleos_fisicos": _format_number(cores),
        "threads": _format_number(threads),
        "cache_l3_mib": _format_number(parse_number(_value(row, columns, "l3"))),
        "clock_base_ghz": _format_number(base_clock),
        "clock_boost_ghz": _format_number(boost_clock),
        "preco_brl": _format_number(parse_price(price)),
        "mercado_preco": _value(row, columns, "market"),
        "fonte_preco": _value(row, columns, "price_source"),
        "data_preco": _value(row, columns, "price_date"),
        "orcamento_max_brl": _format_number(budget),
        "status_orcamento": _budget_status(price, budget),
        "placa_mae_usuario": _value(row, columns, "user_motherboard"),
        "bios_usuario": _value(row, columns, "user_bios"),
        "memoria_usuario": _value(row, columns, "user_memory"),
        "refrigeracao_usuario": _value(row, columns, "user_cooling"),
        "fonte_usuario": _value(row, columns, "user_psu"),
        "compatibilidade_verificada": "nao",
        "observacoes_compatibilidade": _value(row, columns, "compatibility_notes"),
        "tipo_classificacao": "heuristica_nao_benchmark",
        "limitacoes": (
            "Nota experimental por regras, nao benchmark; nao prediz FPS ou "
            "desempenho em programas. Trabalho geral e renderizacao nao "
            "classificados. Preco e compatibilidade nao sao inferidos."
        ),
        "arquivo_origem": source_name,
        "planilha_origem": sheet_name,
    })
    result.update(classify(
        architecture,
        cores,
        threads,
        parse_number(_value(row, columns, "l3")),
    ))
    return result


def classify_file(input_path: Path, output_path: Path, platform: str,
                  budget: float | None,
                  only_within_budget: bool = False) -> tuple[list[dict[str, str]], list[str]]:
    if input_path.resolve() == output_path.resolve():
        raise ValueError("a saida precisa ser diferente do arquivo de entrada")
    if input_path.suffix.lower() == ".xlsx":
        sheets = read_xlsx(input_path)
    elif input_path.suffix.lower() == ".csv":
        sheets = read_csv(input_path)
    else:
        raise ValueError("formato nao suportado; use CSV ou XLSX")
    if not sheets:
        raise ValueError("nenhuma planilha com cabecalhos de CPU reconhecidos foi encontrada")

    results: list[dict[str, str]] = []
    warnings: list[str] = []
    for sheet_name, headers, rows in sheets:
        columns = find_columns(headers)
        if columns["nome"] is None or columns["arquitetura"] is None:
            warnings.append(f"{sheet_name}: faltam as colunas nome ou arquitetura")
            continue
        for row in rows:
            normalized = normalize_record(
                row, columns, input_path.name, sheet_name, platform, budget
            )
            if normalized is not None:
                results.append(normalized)
    if not results:
        raise ValueError("nenhum processador com dados reconhecidos foi encontrado")
    if only_within_budget:
        results = [
            row for row in results if row["status_orcamento"] == "dentro_orcamento"
        ]
        if not results:
            raise ValueError(
                "nenhuma CPU tem preco informado dentro do orcamento; "
                "a planilha de origem nao foi alterada"
            )
    if budget is not None and all(not result["preco_brl"] for result in results):
        warnings.append("a origem nao contem precos; o filtro de orcamento ficou inconclusivo")
    with output_path.open("w", encoding="utf-8-sig", newline="") as output:
        writer = csv.DictWriter(
            output,
            fieldnames=OUTPUT_COLUMNS,
            delimiter=";",
            extrasaction="ignore",
        )
        writer.writeheader()
        writer.writerows(results)
    return results, warnings


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description=(
            "Normaliza dados de CPU de CSV/XLSX e gera notas heuristicas "
            "explicitamente nao verificadas."
        )
    )
    parser.add_argument("entrada", type=Path, help="arquivo CSV ou XLSX; nunca e alterado")
    parser.add_argument(
        "-o", "--saida", type=Path,
        help="CSV de saida (padrao: <entrada>_catalogo_exploratorio.csv)",
    )
    parser.add_argument(
        "--plataforma", default=UNCONFIRMED,
        help="plataforma da tabela, por exemplo AM4 ou AM5; nao e inferida do nome do arquivo",
    )
    parser.add_argument(
        "--orcamento", type=float,
        help="orcamento maximo em reais; marca cada linha como dentro/acima/inconclusiva",
    )
    parser.add_argument(
        "--somente-dentro-orcamento", action="store_true",
        help="mantem apenas CPUs com preco informado dentro do orcamento (requer --orcamento)",
    )
    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    input_path = args.entrada
    output_path = args.saida or input_path.with_name(
        f"{input_path.stem}_catalogo_exploratorio.csv"
    )
    if args.orcamento is not None and (
        not math.isfinite(args.orcamento) or args.orcamento < 0
    ):
        parser.error("--orcamento deve ser um numero finito nao negativo")
    if args.somente_dentro_orcamento and args.orcamento is None:
        parser.error("--somente-dentro-orcamento requer --orcamento")
    try:
        results, warnings = classify_file(
            input_path, output_path, args.plataforma.strip(), args.orcamento,
            args.somente_dentro_orcamento,
        )
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        print(f"Erro: {error}", file=sys.stderr)
        return 1
    game_scores = sum(
        row["nota_jogos_heuristica"] != UNCONFIRMED for row in results
    )
    parallel_scores = sum(
        row["nota_carga_paralela_heuristica"] != UNCONFIRMED for row in results
    )
    print(
        f"{len(results)} CPUs normalizadas; jogos heuristico: {game_scores}; "
        f"carga paralela heuristica: {parallel_scores}."
    )
    for warning in warnings:
        print(f"Aviso: {warning}", file=sys.stderr)
    print(
        "Trabalho geral e renderizacao ficaram nao classificados; "
        "nao ha benchmark, precos ou compatibilidade verificada."
    )
    print(f"Catalogo gerado sem alterar a origem: {output_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
