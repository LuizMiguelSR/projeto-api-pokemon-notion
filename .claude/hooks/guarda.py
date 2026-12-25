#!/usr/bin/env python3
"""Antes de um comando: barra commit e push na master, force push, --no-verify e leitura de .env.

É uma proteção contra descuido do agente, não uma barreira de segurança: o que garante a master
é a proteção de branch no GitHub.
"""
import json
import re
import subprocess
import sys

ENV = re.compile(r"(?:^|[\s/\"'=<(:])\.env(?:\.(?!(?:local\.)?example\b)[\w-]+)*(?![\w.-])")
GIT = r"\bgit\b(?:\s+-[cC]\s+\S+|\s+--?[\w-]+(?:=\S+)?)*\s+"


def branch(cwd):
    out = subprocess.run(["git", "branch", "--show-current"], cwd=cwd, capture_output=True, text=True)
    return out.stdout.strip()


def reason(tool, data, cwd):
    if tool in ("Read", "Edit", "Write"):
        if ENV.search(data.get("file_path", "")):
            return "Arquivo .env tem segredos. Use o .example correspondente."
        return None

    command = data.get("command", "")
    if ENV.search(command):
        return "O comando usa um arquivo .env, que tem segredos. Use o .example correspondente."
    if re.search(GIT + r"(?:commit|push)\b[^\n;&|]*--no-verify", command):
        return "Não pule os hooks do Git: corrija o que eles apontam."
    push = re.search(GIT + r"push\b([^\n;&|]*)", command)
    if push:
        args = push.group(1)
        if re.search(r"(?:^|\s)(?:--force(?:-with-lease)?\b|-f\b|\+\S+)", args):
            return "Force push é decisão do dono do projeto."
        if re.search(r"(?:[\s:/])master(?:\s|$)", args) or branch(cwd) == "master":
            return "Não faça push na master: abra um PR."
    if re.search(GIT + r"commit\b", command) and branch(cwd) == "master" \
            and not re.search(GIT + r"(?:switch\s+-c|checkout\s+-b)\b", command):
        return "Não faça commit na master: crie uma branch."
    return None


def main():
    event = json.load(sys.stdin)
    why = reason(event.get("tool_name"), event.get("tool_input") or {}, event.get("cwd") or ".")
    if why:
        print(why, file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
