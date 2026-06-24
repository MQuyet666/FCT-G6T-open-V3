from __future__ import annotations

from contextlib import redirect_stderr, redirect_stdout
from dataclasses import dataclass
import os
from pathlib import Path
import subprocess
import sys
from typing import Callable

try:
    import esptool  # type: ignore[import-not-found]
except ImportError:  # pragma: no cover - handled at runtime by run_esptool_entrypoint
    esptool = None


@dataclass(slots=True)
class FlashRequest:
    port: str
    flash_args_path: str
    chip: str = "esp32s3"
    baudrate: int = 460800
    python_executable: str = sys.executable
    operation: str = "write_flash"


@dataclass(slots=True)
class FlashResult:
    ok: bool
    command: list[str]
    returncode: int
    output: str
    progress_lines: list[str]


class _FlashOutputWriter:
    def __init__(self, on_output: Callable[[str], None] | None, progress_lines: list[str]) -> None:
        self._on_output = on_output
        self._progress_lines = progress_lines
        self._chunks: list[str] = []
        self._pending = ""

    def write(self, text: str) -> int:
        if not text:
            return 0
        self._chunks.append(text)
        normalized = text.replace("\r", "\n")
        self._pending += normalized
        while "\n" in self._pending:
            line, self._pending = self._pending.split("\n", 1)
            self._emit_line(line)
        return len(text)

    def flush(self) -> None:
        if self._pending:
            self._emit_line(self._pending)
            self._pending = ""

    @property
    def output(self) -> str:
        return "".join(self._chunks)

    def _emit_line(self, line: str) -> None:
        text = line.strip()
        if not text:
            return
        if self._on_output is not None:
            self._on_output(text)
        if "Writing at" in text or "Erasing" in text or "Compressed" in text:
            self._progress_lines.append(text)


class EsptoolFlashService:
    def build_command(self, request: FlashRequest) -> list[str]:
        port = request.port.strip()
        if not port:
            raise ValueError("Chưa chọn COM port để flash")
        operation = request.operation.strip() or "write_flash"

        esptool_args = [
            "--chip",
            request.chip,
            "-p",
            port,
            "-b",
            str(request.baudrate),
        ]

        if operation == "write_flash":
            flash_args_path = Path(request.flash_args_path).expanduser().resolve()
            if not flash_args_path.is_file():
                raise ValueError("flash_args không tồn tại")
            esptool_args.extend(["write_flash", f"@{flash_args_path}"])
        elif operation == "erase_flash":
            esptool_args.append("erase_flash")
        else:
            raise ValueError(f"Flash operation không hỗ trợ: {operation}")

        if getattr(sys, "frozen", False):
            return [sys.executable, "--run-esptool", *esptool_args]
        return [
            request.python_executable,
            "-u",
            "-m",
            "esptool",
            *esptool_args,
        ]

    def flash(
        self,
        request: FlashRequest,
        timeout: int = 900,
        on_output: Callable[[str], None] | None = None,
    ) -> FlashResult:
        if getattr(sys, "frozen", False):
            return self._flash_frozen(request, on_output=on_output)

        command: list[str] = []
        work_dir = None
        progress_lines: list[str] = []
        
        try:
            command = self.build_command(request)
            if request.operation == "write_flash":
                flash_args_path = Path(request.flash_args_path).expanduser().resolve()
                work_dir = flash_args_path.parent

            # Use Popen to stream output in real-time with line buffering
            process = subprocess.Popen(
                command,
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                cwd=str(work_dir) if work_dir is not None else None,
                bufsize=1,  # Line-buffered
            )

            stdout_data = []
            try:
                for line in process.stdout:
                    line = line.rstrip("\n")
                    stdout_data.append(line)
                    if on_output:
                        on_output(line)
                    # Track progress-like lines
                    if "Writing at" in line or "Erasing" in line or "Compressed" in line:
                        progress_lines.append(line)

                returncode = process.wait(timeout=timeout)
            except subprocess.TimeoutExpired:
                process.kill()
                returncode = -1
                if on_output:
                    on_output("ERROR: Flash timeout")

        except Exception as exc:
            return FlashResult(
                ok=False,
                command=command,
                returncode=-1,
                output=str(exc),
                progress_lines=progress_lines,
            )

        output_parts = []
        if stdout_data:
            output_parts.extend(stdout_data)

        if command:
            output_parts.insert(0, f"CMD: {' '.join(str(part) for part in command)}")
            if work_dir:
                output_parts.insert(1, f"CWD: {work_dir}")

        output = "\n".join(part for part in output_parts if part) or "(no output)"

        return FlashResult(
            ok=returncode == 0,
            command=command,
            returncode=returncode,
            output=output,
            progress_lines=progress_lines,
        )

    def _flash_frozen(
        self,
        request: FlashRequest,
        on_output: Callable[[str], None] | None = None,
    ) -> FlashResult:
        command: list[str] = []
        progress_lines: list[str] = []

        try:
            command = self.build_command(request)
            work_dir = None
            if request.operation == "write_flash":
                flash_args_path = Path(request.flash_args_path).expanduser().resolve()
                work_dir = flash_args_path.parent
            writer = _FlashOutputWriter(on_output, progress_lines)
            previous_cwd = Path.cwd()
            try:
                if work_dir is not None:
                    os.chdir(work_dir)
                with redirect_stdout(writer), redirect_stderr(writer):
                    returncode = run_esptool_entrypoint(command[2:])
            finally:
                writer.flush()
                if work_dir is not None:
                    os.chdir(previous_cwd)
        except Exception as exc:
            return FlashResult(
                ok=False,
                command=command,
                returncode=-1,
                output=str(exc),
                progress_lines=progress_lines,
            )

        output_parts = []
        if command:
            output_parts.append(f"CMD: {' '.join(str(part) for part in command)}")
            output_parts.append(f"CWD: {work_dir}")
        output_parts.append(writer.output.strip() or "(no output)")

        return FlashResult(
            ok=returncode == 0,
            command=command,
            returncode=returncode,
            output="\n".join(part for part in output_parts if part),
            progress_lines=progress_lines,
        )


def run_esptool_entrypoint(argv: list[str]) -> int:
    if esptool is None:
        print("ERROR: Thiếu dependency esptool", file=sys.stderr)
        return 1
    try:
        result = esptool.main(argv)
    except SystemExit as exc:
        if isinstance(exc.code, int):
            return exc.code
        return 0 if exc.code in (None, False) else 1
    except Exception as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1
    if isinstance(result, int):
        return result
    return 0
