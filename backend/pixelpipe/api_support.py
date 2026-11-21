"""Shared project lookup, HTTP error mapping and job mutation guard."""
from __future__ import annotations

import logging

from fastapi import HTTPException

from . import generation
from .workbench import CharacterBusy, _job_guard, get_workbench


def wb(pid: str):
    try:
        return get_workbench(pid)
    except FileNotFoundError as e:
        raise HTTPException(404, str(e)) from e


def _call(fn, *args):
    try:
        return fn(*args)
    except KeyError as e:
        raise HTTPException(404, str(e)) from e
    except CharacterBusy as e:
        raise HTTPException(409, str(e)) from e
    except generation.QuotaExceeded as e:
        raise HTTPException(409, str(e)) from e
    except (ValueError, OSError) as e:
        if isinstance(e, OSError):   # a file error says nothing about where: keep the traceback in the server log
            logging.getLogger("uvicorn.error").exception("file error in %s", getattr(fn, "__name__", fn))
        raise HTTPException(400, str(e)) from e


def _job_call(fn, *args):
    """Keep a character reset atomic with respect to new draws and their workers."""
    with _job_guard:
        return _call(fn, *args)
