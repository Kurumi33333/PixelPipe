"""Pipeline overview for the front-end's workflow graph: one node per stage with progress, state and what to do next.

Mixed into Workbench; read-only, computed from the store and the project folder on every call.
"""
from __future__ import annotations

from .config import mirror_source

# (id, label, page suffix of the app route)
STAGES = [
    ("world", "世界观", "world"),
    ("roster", "资产设定集", "roster"),
    ("sheets", "设计稿", "roster"),
    ("views", "四面", ""),
    ("cells", "动作", ""),
    ("review", "审核", "review"),
    ("export", "导出资产包", "export"),
]


class WorkflowMixin:
    def workflow_status(self) -> dict:
        w = self.get_world()
        roster = self.db.all("SELECT id, category, character_id FROM roster")
        proposals = self.db.all("SELECT id FROM roster_proposals WHERE status = 'pending' AND kind != 'analyze'")
        chars = self.db.all("SELECT id, bible_status, sheet_id FROM characters")
        motion_specs = [s for s in self.db.all("SELECT clip, direction, status FROM specs WHERE clip != 'view'")
                        if not mirror_source(s["direction"])]
        specs = {"n": len(motion_specs), "ok": sum(s["status"] == "approved" for s in motion_specs)}
        view_specs = [s for s in self.db.all("SELECT direction, status FROM specs WHERE clip = 'view'") if not mirror_source(s["direction"])]
        views = {"n": len(view_specs), "ok": sum(s["status"] == "approved" for s in view_specs)}
        # same rule as the cells: a cell that already has its pick keeps its spares out of the count
        pending = sum(not mirror_source(s["direction"]) for s in self.db.all(
            "SELECT s.clip, s.direction FROM candidates c JOIN specs s ON s.id = c.spec_id "
            "WHERE c.status = 'pending' AND c.report IS NOT NULL "
            "AND NOT EXISTS (SELECT 1 FROM candidates a WHERE a.spec_id = c.spec_id AND a.status = 'approved')"))
        exported = self.db.one("SELECT count(*) AS n FROM assets")["n"]
        classified = sum(1 for r in roster if r["category"])

        # id -> (count, total, needs the user right now, hint)
        raw = {
            "world": (len(w["docs"]), None, not w["docs"], f"{len(w['docs'])} 份文档" if w["docs"] else "上传世界观文档，后面的 Agent 分析都以它为依据"),
            "roster": (classified, len(roster),
                       bool(proposals) or (bool(roster) and classified < len(roster)) or (not roster and bool(w["docs"])),
                       f"{len(proposals)} 个提案待你审核" if proposals else
                       "资产清单为空；分析只列候选，要录入请用「追加资产」" if not roster and w["docs"] else
                       "还没有资产，先上传世界观文档" if not roster else
                       f"{len(roster) - classified} 个条目还没分类" if classified < len(roster) else f"{len(roster)} 个资产已分类"),
            "sheets": (sum(1 for c in chars if c["sheet_id"]), len(chars), False,
                       "还没有建成角色" if not chars else f"{sum(1 for c in chars if not c['sheet_id'])} 个角色还没定稿设计稿"),
            "views": (int(views["ok"]), views["n"], False,
                      "还没有四面格" if not views["n"] else f"{views['n'] - int(views['ok'])} 面未采用"),
            "cells": (int(specs["ok"]), specs["n"], False,
                      "还没有动作格" if not specs["n"] else f"{specs['n'] - int(specs['ok'])} 格未采用"),
            "review": (pending, None, pending > 0, f"{pending} 个候选待审核" if pending else "没有待审核的候选"),
            "export": (exported, None, False, f"{exported} 个已采用资产可导出" if exported else "还没有可导出的资产"),
        }
        done = {
            "world": bool(w["docs"]),
            "roster": bool(roster) and classified == len(roster) and not proposals,
            "sheets": bool(chars) and raw["sheets"][0] == len(chars),
            "views": bool(views["n"]) and int(views["ok"]) == views["n"],
            "cells": bool(specs["n"]) and int(specs["ok"]) == specs["n"],
            "review": pending == 0 and exported > 0,
            "export": exported > 0 and pending == 0,
        }
        nodes, prev_count = [], None
        for sid, label, page in STAGES:
            count, total, needs_user, hint = raw[sid]
            state = "done" if done[sid] else "active" if needs_user else "todo"
            if state == "todo" and not count and prev_count == 0:  # nothing here yet and nothing upstream to start from
                state = "blocked"
            nodes.append({"id": sid, "label": label, "page": page, "state": state, "count": count, "total": total, "hint": hint})
            prev_count = count
        # the first unfinished stage is where the user should go next
        nxt = next((n for n in nodes if n["state"] in ("todo", "blocked")), None)
        if nxt and not any(n["state"] == "active" for n in nodes):
            nxt["state"] = "active" if nxt["state"] == "todo" else nxt["state"]
        ids = [n["id"] for n in nodes]
        return {"nodes": nodes, "edges": [[a, b] for a, b in zip(ids, ids[1:])]}
