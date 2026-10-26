import csv
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import classificar_cpu


def write_xlsx(path: Path, rows: list[list[str]]) -> None:
    workbook = """<?xml version="1.0" encoding="UTF-8"?>
    <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
      <sheets><sheet name="CPUs" sheetId="1" r:id="rId1"/></sheets>
    </workbook>"""
    relationships = """<?xml version="1.0" encoding="UTF-8"?>
    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
      <Relationship Id="rId1" Type="worksheet" Target="worksheets/sheet1.xml"/>
    </Relationships>"""
    sheet_rows = []
    for row_number, values in enumerate(rows, start=1):
        cells = []
        for column_number, value in enumerate(values):
            if not value:
                continue
            column = chr(ord("A") + column_number)
            escaped = (
                value.replace("&", "&amp;")
                .replace("<", "&lt;")
                .replace(">", "&gt;")
            )
            cells.append(
                f'<c r="{column}{row_number}" t="inlineStr">'
                f"<is><t>{escaped}</t></is></c>"
            )
        sheet_rows.append(f'<row r="{row_number}">{"".join(cells)}</row>')
    sheet = (
        '<?xml version="1.0" encoding="UTF-8"?>'
        '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
        f"<sheetData>{''.join(sheet_rows)}</sheetData></worksheet>"
    )
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as archive:
        archive.writestr("xl/workbook.xml", workbook)
        archive.writestr("xl/_rels/workbook.xml.rels", relationships)
        archive.writestr("xl/worksheets/sheet1.xml", sheet)


class CpuCatalogTests(unittest.TestCase):
    def test_xlsx_normalizes_rows_and_skips_section_titles_and_repeated_headers(self):
        headers = [
            "Nome",
            "Núcleos / Threads",
            "Arquitetura",
            "Cache L3",
            "Clock (Base - Boost)",
        ]
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / "cpus.xlsx"
            output = Path(directory) / "catalogo.csv"
            write_xlsx(source, [
                ["Primeira geração"],
                headers,
                ["Ryzen 5 5600", "6 / 12", "Zen 3", "32 MB", "3.5 GHz - 4.4 GHz"],
                headers,
                ["Ryzen 7 5800X", "8 / 16", "Zen 3", "32 MB", "3.8 GHz - 4.7 GHz"],
            ])
            original = source.read_bytes()

            results, warnings = classificar_cpu.classify_file(
                source, output, "AM4", 1000
            )

            self.assertEqual(len(results), 2)
            self.assertEqual(warnings, [
                "a origem nao contem precos; o filtro de orcamento ficou inconclusivo"
            ])
            self.assertEqual(source.read_bytes(), original)
            self.assertEqual(results[0]["plataforma_catalogo"], "AM4")
            self.assertEqual(results[0]["nucleos_fisicos"], "6")
            self.assertEqual(results[0]["threads"], "12")
            self.assertEqual(results[0]["cache_l3_mib"], "32")
            self.assertEqual(results[0]["clock_base_ghz"], "3.5")
            self.assertEqual(results[0]["clock_boost_ghz"], "4.4")
            self.assertEqual(results[0]["nota_jogos_heuristica"], "7")
            self.assertEqual(results[0]["nota_carga_paralela_heuristica"], "7")
            self.assertEqual(results[0]["nota_trabalho_geral"], "nao_classificado")
            self.assertEqual(results[0]["nota_renderizacao"], "nao_classificado")
            self.assertEqual(results[0]["status_orcamento"], "preco_nao_informado")
            self.assertEqual(results[0]["compatibilidade_verificada"], "nao")
            with output.open(encoding="utf-8-sig", newline="") as stream:
                output_rows = list(csv.DictReader(stream, delimiter=";"))
            self.assertEqual(len(output_rows), 2)
            self.assertEqual(tuple(output_rows[0]), classificar_cpu.OUTPUT_COLUMNS)

    def test_price_is_separate_from_scores_and_budget_is_only_a_filter(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / "catalogo.csv"
            output = Path(directory) / "catalogo_out.csv"
            source.write_text(
                "Nome;Arquitetura;Núcleos;Threads;L3 MB;Preço R$;Mercado;Fonte preço;Data preço\n"
                "Ryzen 7 5800X;Zen 3;8;16;32;1500;BR;https://example.invalid/cpu;2026-10-19\n",
                encoding="utf-8",
            )
            rows, _ = classificar_cpu.classify_file(source, output, "AM4", 1600)
            self.assertEqual(rows[0]["preco_brl"], "1500")
            self.assertEqual(rows[0]["mercado_preco"], "BR")
            self.assertEqual(rows[0]["fonte_preco"], "https://example.invalid/cpu")
            self.assertEqual(rows[0]["data_preco"], "2026-10-19")
            self.assertEqual(rows[0]["status_orcamento"], "dentro_orcamento")
            self.assertEqual(rows[0]["nota_jogos_heuristica"], "7")
            self.assertEqual(rows[0]["compatibilidade_verificada"], "nao")

            rows, _ = classificar_cpu.classify_file(source, output, "AM4", 1499)
            self.assertEqual(rows[0]["status_orcamento"], "acima_orcamento")
            self.assertEqual(rows[0]["nota_jogos_heuristica"], "7")

    def test_budget_filter_keeps_only_priced_candidates_under_limit(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / "catalogo.csv"
            output = Path(directory) / "catalogo_out.csv"
            source.write_text(
                "Nome;Arquitetura;Núcleos;Threads;L3;Preço\n"
                "CPU econômica;Zen 3;8;16;32;900\n"
                "CPU cara;Zen 4;8;16;32;1900\n"
                "CPU sem preço;Zen 3;6;12;32;\n",
                encoding="utf-8",
            )
            rows, _ = classificar_cpu.classify_file(
                source, output, "AM4", 1000, only_within_budget=True
            )
            self.assertEqual([row["nome"] for row in rows], ["CPU econômica"])
            with self.assertRaisesRegex(ValueError, "nenhuma CPU tem preco informado"):
                classificar_cpu.classify_file(
                    source, output, "AM4", 800, only_within_budget=True
                )

    def test_unrecognized_architecture_stays_unclassified(self):
        result = classificar_cpu.classify(
            "arquitetura desconhecida", 8, 16, 32
        )
        self.assertEqual(result["nota_jogos_heuristica"], "nao_confirmado")
        self.assertEqual(result["nota_carga_paralela_heuristica"], "nao_confirmado")
        self.assertIn("arquitetura nao reconhecida", result["pendencias"])

    def test_never_overwrites_input_file(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / "cpus.csv"
            source.write_text(
                "Nome;Arquitetura;Núcleos;Threads;L3\n"
                "CPU;Zen 3;8;16;32\n",
                encoding="utf-8",
            )
            with self.assertRaisesRegex(ValueError, "saida precisa ser diferente"):
                classificar_cpu.classify_file(source, source, "AM4", None)

    def test_price_format_and_unknown_budget_are_explicit(self):
        self.assertEqual(classificar_cpu.parse_price("R$ 1.599,90"), 1599.9)
        self.assertEqual(classificar_cpu.parse_price("R$ 1,599.90"), 1599.9)
        self.assertEqual(classificar_cpu.parse_price("R$ 1500"), 1500.0)
        self.assertEqual(classificar_cpu._budget_status("", None), "orcamento_nao_informado")
        self.assertEqual(classificar_cpu._budget_status("", 1200), "preco_nao_informado")


if __name__ == "__main__":
    unittest.main()
