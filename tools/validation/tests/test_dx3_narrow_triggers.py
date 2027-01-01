"""Regression tests for DX3 W1 Step 1 narrowed planner triggers and tests/**/*.cs self-tests."""

import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
import boundaries
import changes
import choice
import graph
import planner
import runner
import trigger_guards
from gitfixture import Repo

ROOT = Path(__file__).resolve().parents[3]
IOS_EXPORTS = "tools/Ravia.IosExports.targets"
MANIFEST_PATH = planner.MANIFEST


def _has_commit(sha):
    try:
        return bool(changes.one(ROOT, "rev-parse", "--verify", "--quiet", f"{sha}^{{commit}}"))
    except Exception:
        return False


class Step1NarrowTriggersTests(unittest.TestCase):
    """Real-repository tests for Ravia.IosExports.targets, additive modules.json, and tests/**/*.cs."""

    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.manifest_text = (ROOT / MANIFEST_PATH).read_text(encoding="utf-8")
        cls.manifest_raw = json.loads(cls.manifest_text)
        cls.tree = graph.work_tree(ROOT)
        cls.graph = graph.build(cls.tree, cls.manifest)

    def overlay(self, removed=(), added=None):
        added = added or {}
        return graph.Tree(
            (self.tree.files - set(removed)) | set(added),
            lambda paths: {
                **self.tree.read([p for p in paths if p not in added]),
                **{p: added[p] for p in paths if p in added},
            },
        )

    def compose_for(self, *paths, current=None, prior=None, manifest=None,
                    before_tree=None, after_tree=None, file_diffs=None):
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="test")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        for p in paths:
            snap.add(p, "unstaged: modified")
        return planner.compose(
            snap, current or self.graph, prior or self.graph, manifest or self.manifest,
            before_tree=before_tree, after_tree=after_tree, file_diffs=file_diffs,
        )

    def ids(self, plan, section="checks"):
        return {c["check"] for c in plan[section]}

    # 1. tools/Ravia.IosExports.targets narrowing & boundary guards

    def test_ios_exports_only_edit_stays_affected_with_exact_scope(self):
        self.assertNotIn(IOS_EXPORTS, self.graph.shared)
        plan = self.compose_for(IOS_EXPORTS)
        self.assertEqual("affected", plan["mode"])
        self.assertEqual([], plan["escalations"])
        self.assertEqual({
            "samples/Ravia.Samples.M10.iOS/Ravia.Samples.M10.iOS.csproj",
            "samples/Ravia.Samples.M2c.iOS/Ravia.Samples.M2c.iOS.csproj",
            "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj",
            "src/Ravia.Native.Three.ios/Ravia.Native.Three.ios.csproj",
            "src/Ravia.Native.ios/Ravia.Native.ios.csproj",
            "tests/SurfaceTimeoutVerification/iOS/Ravia.Verification.Timeout.iOS.csproj",
        }, {item["node"] for item in plan["affected"]})
        self.assertEqual({
            ("build.strict", "src/Ravia.Native.Three.ios/Ravia.Native.Three.ios.csproj"),
            ("build.strict", "src/Ravia.Native.ios/Ravia.Native.ios.csproj"),
            ("test.integration", ""),
            ("test.rendering", ""),
            ("test.tools", ""),
            ("text.whitespace", ""),
        }, {(c["check"], c["subject"]) for c in plan["checks"]})
        by_id = {c["check"]: c for c in plan["checks"]}
        self.assertEqual(
            "FullyQualifiedName~M9MacOsBaselineTests|FullyQualifiedName~MobileNativeAotDefaultsTests",
            by_id["test.integration"]["filter"],
        )
        self.assertEqual("FullyQualifiedName~LaneDM15HostOwnershipTests", by_id["test.rendering"]["filter"])
        self.assertEqual(
            "FullyQualifiedName~LaneDW3bBoundaryAbiAndZeroGcTests|"
            "FullyQualifiedName~M6c2aPackagingAndHotReloadTests",
            by_id["test.tools"]["filter"],
        )
        self.assertEqual({
            "aot.mobile-android", "aot.mobile-ios", "build.ios", "build.ios-three",
            "native.modes", "package.pack", "package.pack-optional",
            "package.verify", "package.verify-three",
        }, self.ids(plan, "integration_extras"))

    def test_ios_exports_boundary_mutations_fail_and_restore_full_fallback(self):
        targets_path = "Directory.Build.targets"
        targets_orig = self.tree.read([targets_path])[targets_path].decode("utf-8-sig")
        props_path = "Directory.Build.props"
        props_orig = self.tree.read([props_path])[props_path].decode("utf-8-sig")

        # 1a. Altered condition in Directory.Build.targets -> boundary FAIL + planner falls back to full.
        for label, mutated in (
            ("dropped OutputType", targets_orig.replace(
                "Condition=\"'$(RaviaTargetPlatform)' == 'ios' and '$(OutputType)' == 'Exe'\"",
                "Condition=\"'$(RaviaTargetPlatform)' == 'ios'\"")),
            ("removed condition", targets_orig.replace(
                " Condition=\"'$(RaviaTargetPlatform)' == 'ios' and '$(OutputType)' == 'Exe'\"", "")),
            ("or instead of and", targets_orig.replace(
                "'$(RaviaTargetPlatform)' == 'ios' and '$(OutputType)' == 'Exe'",
                "'$(RaviaTargetPlatform)' == 'ios' or '$(OutputType)' == 'Exe'")),
        ):
            with self.subTest(case=label):
                tree = self.overlay(added={targets_path: mutated.encode()})
                g = graph.build(tree, self.manifest)
                problems = trigger_guards.check_conditional_imports(self.manifest, tree, g)
                self.assertTrue(any("condition" in p for p in problems), problems)
                self.assertIn(IOS_EXPORTS, g.shared)
                plan = self.compose_for(IOS_EXPORTS, current=g, prior=g)
                self.assertEqual("full", plan["mode"])

        # 1b-i. Removed import in Directory.Build.targets -> boundary FAIL.
        removed_imp = targets_orig.replace(
            '<Import Project="tools/Ravia.IosExports.targets" '
            'Condition="\'$(RaviaTargetPlatform)\' == \'ios\' and \'$(OutputType)\' == \'Exe\'" />',
            "",
        )
        t_rm = self.overlay(added={targets_path: removed_imp.encode()})
        p_rm = trigger_guards.check_conditional_imports(self.manifest, t_rm, graph.build(t_rm, self.manifest))
        self.assertTrue(any("missing import" in p for p in p_rm), p_rm)

        # 1b-ii. Duplicate import in Directory.Build.targets -> boundary FAIL.
        dup_imp = targets_orig.replace(
            '<Import Project="tools/Ravia.IosExports.targets" '
            'Condition="\'$(RaviaTargetPlatform)\' == \'ios\' and \'$(OutputType)\' == \'Exe\'" />',
            '<Import Project="tools/Ravia.IosExports.targets" '
            'Condition="\'$(RaviaTargetPlatform)\' == \'ios\' and \'$(OutputType)\' == \'Exe\'" />\n'
            '  <Import Project="tools/Ravia.IosExports.targets" '
            'Condition="\'$(RaviaTargetPlatform)\' == \'ios\' and \'$(OutputType)\' == \'Exe\'" />',
        )
        t_dup = self.overlay(added={targets_path: dup_imp.encode()})
        p_dup = trigger_guards.check_conditional_imports(self.manifest, t_dup, graph.build(t_dup, self.manifest))
        self.assertTrue(any("duplicate imports" in p for p in p_dup), p_dup)

        # 1b-iii. Added import in another shared file (Directory.Build.props) -> boundary FAIL + full fallback.
        props_imp = props_orig.replace("</Project>", '  <Import Project="tools/Ravia.IosExports.targets" />\n</Project>')
        t_sh = self.overlay(added={props_path: props_imp.encode()})
        g_sh = graph.build(t_sh, self.manifest)
        p_sh = trigger_guards.check_conditional_imports(self.manifest, t_sh, g_sh)
        self.assertTrue(any("unexpected shared import" in p and props_path in p for p in p_sh), p_sh)
        self.assertEqual("full", self.compose_for(IOS_EXPORTS, current=g_sh, prior=g_sh)["mode"])

        # 1c. Unlisted iOS executable (adding OutputType=Exe to Ravia.Host.iOS, or adding net11.0-ios to M0).
        host_ios = "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj"
        host_ios_orig = self.tree.read([host_ios])[host_ios].decode("utf-8-sig")
        host_ios_exe = host_ios_orig.replace("</PropertyGroup>", "  <OutputType>Exe</OutputType>\n  </PropertyGroup>", 1)
        t_exe = self.overlay(added={host_ios: host_ios_exe.encode()})
        p_exe = trigger_guards.check_conditional_imports(self.manifest, t_exe, graph.build(t_exe, self.manifest))
        self.assertTrue(any("missing importer" in p and host_ios in p for p in p_exe), p_exe)

        m0 = "samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj"
        m0_orig = self.tree.read([m0])[m0].decode("utf-8-sig")
        m0_multi = m0_orig.replace("</PropertyGroup>", "  <TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>\n  </PropertyGroup>", 1)
        t_m0 = self.overlay(added={m0: m0_multi.encode()})
        p_m0 = trigger_guards.check_conditional_imports(self.manifest, t_m0, graph.build(t_m0, self.manifest))
        self.assertTrue(any("missing importer" in p and m0 in p for p in p_m0), p_m0)

        # 1c-ext. Property indirection & imported-props TFM shadowing (Finding 2).
        m0_ind = m0_orig.replace(
            "</PropertyGroup>",
            "  <_AppTfms>net11.0;net11.0-ios</_AppTfms>\n  <TargetFrameworks>$(_AppTfms)</TargetFrameworks>\n  </PropertyGroup>",
            1,
        )
        t_m0_ind = self.overlay(added={m0: m0_ind.encode()})
        p_m0_ind = trigger_guards.check_conditional_imports(self.manifest, t_m0_ind, graph.build(t_m0_ind, self.manifest))
        self.assertTrue(any("missing importer" in p and m0 in p for p in p_m0_ind), p_m0_ind)

        host_ind = host_ios_orig.replace(
            "</PropertyGroup>",
            "  <_OutKind>Exe</_OutKind>\n  <OutputType>$(_OutKind)</OutputType>\n  </PropertyGroup>",
            1,
        )
        t_host_ind = self.overlay(added={host_ios: host_ind.encode()})
        p_host_ind = trigger_guards.check_conditional_imports(self.manifest, t_host_ind, graph.build(t_host_ind, self.manifest))
        self.assertTrue(any("missing importer" in p and host_ios in p for p in p_host_ind), p_host_ind)

        ios_props = "samples/Ravia.Samples.M0/IosBase.props"
        m0_imp_props = m0_orig.replace("</Project>", '  <Import Project="IosBase.props" />\n</Project>')
        t_shadow = self.overlay(added={
            ios_props: b"<Project><PropertyGroup><TargetFramework>net11.0-ios</TargetFramework></PropertyGroup></Project>\n",
            m0: m0_imp_props.encode(),
        })
        p_shadow = trigger_guards.check_conditional_imports(self.manifest, t_shadow, graph.build(t_shadow, self.manifest))
        self.assertTrue(any("missing importer" in p and m0 in p for p in p_shadow), p_shadow)

        m0_unexp = m0_orig.replace("</PropertyGroup>", "  <TargetFramework>$(MysteryTfm)</TargetFramework>\n  </PropertyGroup>", 1)
        t_unexp = self.overlay(added={m0: m0_unexp.encode()})
        p_unexp = trigger_guards.check_conditional_imports(self.manifest, t_unexp, graph.build(t_unexp, self.manifest))
        self.assertTrue(any("unexpanded TargetFramework" in p and m0 in p for p in p_unexp), p_unexp)

        # 1d. Unlisted direct import in another .csproj -> boundary FAIL, graph still tracks edge.
        cam = "src/Ravia.Camera.Apple/Ravia.Camera.Apple.csproj"
        cam_orig = self.tree.read([cam])[cam].decode("utf-8-sig")
        cam_imp = cam_orig.replace("</Project>", '  <Import Project="../../tools/Ravia.IosExports.targets" />\n</Project>')
        t_dir = self.overlay(added={cam: cam_imp.encode()})
        g_dir = graph.build(t_dir, self.manifest)
        p_dir = trigger_guards.check_conditional_imports(self.manifest, t_dir, g_dir)
        self.assertTrue(any("missing importer" in p and cam in p for p in p_dir), p_dir)
        self.assertIn(cam, g_dir.exact[IOS_EXPORTS])

        # 1e. Stale importer listed, or native package drops direct import while still listed.
        m_extra = copy.deepcopy(self.manifest)
        m_extra["graph"]["conditional_imports"][IOS_EXPORTS]["importers"].append(host_ios)
        p_stale = trigger_guards.check_conditional_imports(m_extra, self.tree, self.graph)
        self.assertTrue(any("stale or non-matching importer" in p and host_ios in p for p in p_stale), p_stale)

        nat_ios = "src/Ravia.Native.ios/Ravia.Native.ios.csproj"
        nat_orig = self.tree.read([nat_ios])[nat_ios].decode("utf-8-sig")
        nat_drop = nat_orig.replace('<Import Project="../../tools/Ravia.IosExports.targets" />', "")
        t_drop = self.overlay(added={nat_ios: nat_drop.encode()})
        p_drop = trigger_guards.check_conditional_imports(self.manifest, t_drop, graph.build(t_drop, self.manifest))
        self.assertTrue(any("stale or non-matching importer" in p and nat_ios in p for p in p_drop), p_drop)

    # 2. Additive tools/validation/modules.json narrowing

    def _plan_manifest_edit(self, mutate_fn, extra_paths=()):
        after_raw = copy.deepcopy(self.manifest_raw)
        mutate_fn(after_raw)
        after_text = json.dumps(after_raw, indent=2) + "\n"
        after_manifest = planner.normalize(after_raw, ROOT)
        return self.compose_for(
            MANIFEST_PATH, *extra_paths,
            manifest=after_manifest,
            file_diffs={MANIFEST_PATH: (self.manifest_text, after_text)},
        )

    def _find_mod(self, raw, mid):
        return next(m for m in raw["modules"] if m["id"] == mid)

    def test_additive_modules_json_must_select_cases(self):
        # 2a-1: added integration check
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "mobile-tools")["integration"].append("build.ios-three"))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({"validation.boundaries", "validation.selftest"}, self.ids(p))
        self.assertEqual({"build.ios-three"}, self.ids(p, "integration_extras"))

        # 2a-2: added integration check pulls its depends (package.pack-optional)
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "host-ios")["integration"].append("package.verify-three"))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({"validation.boundaries", "validation.selftest"}, self.ids(p))
        self.assertEqual({"package.pack-optional", "package.verify-three"}, self.ids(p, "integration_extras"))

        # 2b-1 & 2b-2: added check in checks[] (and make quick recognizes it via Choice.concerning)
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "three-reference")["checks"].append("model.test"))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({"model.test", "validation.boundaries", "validation.selftest"}, self.ids(p))
        self.assertEqual(set(), self.ids(p, "integration_extras"))
        picked_add = choice.quick(p, self.manifest, ROOT)
        self.assertIn("model.test", {i["check"] for i in picked_add.chosen.values()})

        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "design-docs")["checks"].append("docs.build"))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({"docs.build", "validation.boundaries", "validation.selftest"}, self.ids(p))

        # 2c-1: added consumer (test project)
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "three-reference").setdefault("consumers", []).append({
            "node": "tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj",
            "reason": "Disposable consumer check",
        }))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({"test.language-server", "validation.boundaries", "validation.selftest"}, self.ids(p))

        # 2c-2: added consumer (sample app -> build.strict + aot extra)
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "font-tools").setdefault("consumers", []).append({
            "node": "samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj",
            "reason": "Disposable sample consumer",
        }))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({
            ("build.strict", "samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj"),
            ("validation.boundaries", ""),
            ("validation.selftest", ""),
        }, {(c["check"], c["subject"]) for c in p["checks"]})
        self.assertEqual({"aot.M0"}, self.ids(p, "integration_extras"))

        # 2c-3: added consumer with transitive consumers AND on:"direct" checks (Audio.Apple -> M8c2a, M2c.iOS, Ravia.Audio.Tests, package.pack-optional)
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "mobile-tools")["consumers"].append({
            "node": "src/Ravia.Audio.Apple/Ravia.Audio.Apple.csproj",
            "inputs": ["tools/*-apple-xcframework.sh"],
            "reason": "Disposable Apple adapter consumer",
        }))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({
            ("build.strict", "samples/Ravia.Samples.M8c2a/Ravia.Samples.M8c2a.csproj"),
            ("test.audio", ""),
            ("validation.boundaries", ""),
            ("validation.selftest", ""),
        }, {(c["check"], c["subject"]) for c in p["checks"]})
        self.assertEqual({"aot.mobile-ios", "build.ios", "package.pack-optional"}, self.ids(p, "integration_extras"))

        # 2c-4: added consumer whose ONLY checks are on:"direct" (SurfaceTimeoutVerification/iOS)
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "design-docs").setdefault("consumers", []).append({
            "node": "tests/SurfaceTimeoutVerification/iOS/Ravia.Verification.Timeout.iOS.csproj",
            "reason": "Disposable iOS timeout consumer",
        }))
        self.assertEqual("affected", p["mode"])
        self.assertEqual({
            "compile.timeout-ios-Embedded", "compile.timeout-ios-Window",
            "text.whitespace", "validation.boundaries", "validation.selftest",
        }, self.ids(p))

        # 2c-5: added consumer Ravia.Three selects on:"direct" package.pack-optional & package.verify-three
        p = self._plan_manifest_edit(lambda r: self._find_mod(r, "design-docs").setdefault("consumers", []).append({
            "node": "src/Ravia.Three/Ravia.Three.csproj",
            "reason": "Disposable Three consumer",
        }))
        self.assertEqual("affected", p["mode"])
        self.assertLessEqual({"package.pack-optional", "package.verify-three"}, self.ids(p, "integration_extras"))

    def test_non_additive_modules_json_edits_must_stay_full(self):
        cases = {
            "remove integration": lambda r: self._find_mod(r, "mobile-tools")["integration"].pop(),
            "swap integration": lambda r: self._find_mod(r, "mobile-tools")["integration"].__setitem__(-1, "build.ios-three"),
            "duplicate check": lambda r: self._find_mod(r, "mobile-tools")["integration"].append("package.verify"),
            "modify consumer": lambda r: self._find_mod(r, "mobile-tools")["consumers"][0].__setitem__("reason", "edited"),
            "change inputs": lambda r: self._find_mod(r, "design-docs")["inputs"].append("extra/**"),
            "change note": lambda r: self._find_mod(r, "design-docs").__setitem__("note", "added note"),
            "private_inputs module": lambda r: self._find_mod(r, "controls").setdefault("integration", []).append("docs.build"),
            "zero checks/integration module": lambda r: self._find_mod(r, "video").setdefault("integration", []).append("docs.build"),
            "escalate module": lambda r: self._find_mod(r, "validation-rules")["checks"].append("text.whitespace"),
            "reorder modules": lambda r: r["modules"].reverse(),
            "top-level check edit": lambda r: r["checks"][0].__setitem__("note", "edited"),
            "conditional_imports edit": lambda r: r["graph"]["conditional_imports"][IOS_EXPORTS].__setitem__("reason", "edited"),
            "whitespace/no-op edit": lambda r: None,
            "empty consumers list": lambda r: self._find_mod(r, "design-docs").__setitem__("consumers", []),
            "stage full check added": lambda r: self._find_mod(r, "mobile-tools")["integration"].append("aot.desktop"),
            "stage prerequisite added": lambda r: self._find_mod(r, "mobile-tools")["checks"].append("prep.compiler"),
            "template check build.strict added": lambda r: self._find_mod(r, "design-docs")["checks"].append("build.strict"),
            "template check fmt.managed added": lambda r: self._find_mod(r, "design-docs")["checks"].append("fmt.managed"),
            "mixed additive + non-additive": lambda r: (
                self._find_mod(r, "mobile-tools")["integration"].append("build.ios-three"),
                self._find_mod(r, "design-docs")["inputs"].append("other/**"),
            ),
            "nonexistent consumer node": lambda r: self._find_mod(r, "design-docs").setdefault("consumers", []).append({
                "node": "src/DoesNotExist/DoesNotExist.csproj", "reason": "bad",
            }),
        }
        for name, fn in cases.items():
            with self.subTest(case=name):
                p = self._plan_manifest_edit(fn)
                self.assertEqual("full", p["mode"], p["escalations"])
                self.assertEqual({"ci.full"}, self.ids(p))
                self.assertNotIn("validation.boundaries", self.ids(p) | self.ids(p, "integration_extras"))
                self.assertNotIn("validation.test-sources", self.ids(p) | self.ids(p, "integration_extras"))

        # Malformed consumer field types rejected by both manifest_schema.normalize() and classify_manifest_diff().
        for bad_consumer in (
            {"node": "src/Ravia.Maps/Ravia.Maps.csproj", "reason": "", "inputs": ["doc/**"]},
            {"node": "src/Ravia.Maps/Ravia.Maps.csproj", "reason": "ok", "inputs": "doc/**"},
            {"node": "src/Ravia.Maps/Ravia.Maps.csproj", "reason": "ok", "from": "   "},
        ):
            bad_raw = copy.deepcopy(self.manifest_raw)
            self._find_mod(bad_raw, "design-docs").setdefault("consumers", []).append(bad_consumer)
            with self.assertRaises(planner.ManifestError):
                planner.normalize(bad_raw, ROOT)
            self.assertIsNone(trigger_guards.classify_manifest_diff(
                self.manifest_text, json.dumps(bad_raw, indent=2) + "\n", self.manifest, self.graph.nodes,
            ))

        # Raw duplicate JSON keys rejected by _parse_strict_json -> classify_manifest_diff returns None.
        dup_json = self.manifest_text.replace(
            '"checks": ["text.whitespace"]',
            '"checks": ["text.whitespace"], "checks": ["text.whitespace", "model.test"]',
            1,
        )
        self.assertNotEqual(self.manifest_text, dup_json)
        self.assertIsNone(trigger_guards.classify_manifest_diff(
            self.manifest_text, dup_json, self.manifest, self.graph.nodes,
        ))

        # Missing baseline / before_tree is None -> full.
        no_diff = self.compose_for(MANIFEST_PATH)
        self.assertEqual("full", no_diff["mode"])

        # Additive modules.json alongside another validation-rules file -> full.
        mixed_rules = self._plan_manifest_edit(
            lambda r: self._find_mod(r, "mobile-tools")["integration"].append("build.ios-three"),
            extra_paths=("tools/validation/planner.py",),
        )
        self.assertEqual("full", mixed_rules["mode"])

    # 3. Historical W0 fix f29fe881 vs 2125506f

    @unittest.skipUnless(_has_commit("2125506f") and _has_commit("f29fe881"), "W0 commits unavailable")
    def test_historical_f29fe881_selects_exact_13_task_checks_and_11_extras(self):
        before_tree = graph.commit_tree(ROOT, "2125506f")
        after_tree = graph.commit_tree(ROOT, "f29fe881")
        # Overlay current manifest's Step 1 schema additions onto both historical manifests, keeping
        # f29fe881's exact one-line additive change (mobile-tools.integration += package.verify-three).
        before_m_raw = json.loads(before_tree.read([MANIFEST_PATH])[MANIFEST_PATH].decode("utf-8"))
        after_m_raw = json.loads(after_tree.read([MANIFEST_PATH])[MANIFEST_PATH].decode("utf-8"))
        new_checks = [c for c in self.manifest_raw["checks"]
                      if c["id"] in ("validation.boundaries", "validation.test-sources")]
        for raw in (before_m_raw, after_m_raw):
            raw["graph"]["conditional_imports"] = copy.deepcopy(self.manifest_raw["graph"]["conditional_imports"])
            raw["checks"].extend(copy.deepcopy(new_checks))
        before_m_text = json.dumps(before_m_raw, indent=2) + "\n"
        after_m_text = json.dumps(after_m_raw, indent=2) + "\n"
        after_manifest = planner.normalize(after_m_raw, ROOT)

        cur_g = graph.build(after_tree, after_manifest)
        pri_g = graph.build(before_tree, after_manifest)
        base = changes.Baseline(sha="2125506f" * 5, head="f29fe881" * 5, branch="main", source="explicit BASE")
        snap = changes.Snapshot(base, fingerprint="0" * 64)
        changes.read_raw(snap, "committed", changes.git(ROOT, "diff-tree", "-r", *changes.DIFF, "2125506f", "f29fe881"))

        plan = planner.compose(
            snap, cur_g, pri_g, after_manifest,
            before_tree=before_tree, after_tree=after_tree,
            file_diffs={MANIFEST_PATH: (before_m_text, after_m_text)},
        )
        self.assertEqual("affected", plan["mode"], plan["escalations"])
        self.assertEqual([], plan["escalations"])
        self.assertEqual(13, len(plan["checks"]), [(c["check"], c["subject"]) for c in plan["checks"]])
        self.assertEqual({
            ("build.strict", "samples/Ravia.Samples.M2c/Ravia.Samples.M2c.csproj"),
            ("build.strict", "samples/Ravia.Samples.M8c2a/Ravia.Samples.M8c2a.csproj"),
            ("build.strict", "src/Ravia.Native.Three.ios/Ravia.Native.Three.ios.csproj"),
            ("build.strict", "src/Ravia.Native.ios/Ravia.Native.ios.csproj"),
            ("fmt.managed", "tests/Ravia.Tests/Ravia.Tests.csproj"),
            ("test.integration", ""),
            ("test.macos", ""),
            ("test.portable", ""),
            ("test.ravia", ""),
            ("text.shell-syntax", ""),
            ("text.whitespace", ""),
            ("validation.boundaries", ""),
            ("validation.selftest", ""),
        }, {(c["check"], c["subject"]) for c in plan["checks"]})
        self.assertEqual({
            "aot.M2c", "aot.mobile-android", "aot.mobile-ios", "build.ios", "build.ios-three",
            "native.modes", "package.pack", "package.pack-optional",
            "package.verify", "package.verify-three", "scan.render-signature",
        }, self.ids(plan, "integration_extras"))
        # validation.test-sources is folded into validation.selftest; scan.project-files into whole test.ravia.
        all_chosen = self.ids(plan) | self.ids(plan, "integration_extras")
        self.assertNotIn("validation.test-sources", all_chosen)
        self.assertNotIn("scan.project-files", all_chosen)

    # 4. Edits of C# files under tests/

    @unittest.skipUnless(_has_commit("f29fe881") and _has_commit("371da5fa"), "W0 commits unavailable")
    def test_historical_371da5fa_selects_four_self_tests_not_full_baseline(self):
        before_tree = graph.commit_tree(ROOT, "f29fe881")
        after_tree = graph.commit_tree(ROOT, "371da5fa")
        # Overlay Step 1 schema additions onto 371da5fa's own manifest so future W1+ suites do not escalate it.
        hist_raw = json.loads(after_tree.read([MANIFEST_PATH])[MANIFEST_PATH].decode("utf-8"))
        new_checks = [c for c in self.manifest_raw["checks"]
                      if c["id"] in ("validation.boundaries", "validation.test-sources")]
        hist_raw["graph"]["conditional_imports"] = copy.deepcopy(self.manifest_raw["graph"]["conditional_imports"])
        hist_raw["checks"].extend(copy.deepcopy(new_checks))
        hist_manifest = planner.normalize(hist_raw, ROOT)
        path = "tests/Ravia.Tests/M6c2aPackagingAndHotReloadTests.cs"
        plan = self.compose_for(
            path,
            current=graph.build(after_tree, hist_manifest),
            prior=graph.build(before_tree, hist_manifest),
            manifest=hist_manifest,
            before_tree=before_tree, after_tree=after_tree,
        )
        self.assertEqual("affected", plan["mode"], plan["escalations"])
        self.assertEqual({"fmt.managed", "test.ravia", "validation.test-sources"}, self.ids(plan))
        self.assertEqual({"scan.render-signature"}, self.ids(plan, "integration_extras"))
        self.assertNotIn("validation.selftest", self.ids(plan))
        picked = choice.quick(plan, hist_manifest, ROOT)
        self.assertEqual({"fmt.managed", "test.ravia"}, {i["check"] for i in picked.chosen.values()})

    def test_tests_cs_path_and_process_edits_escalate_to_full_selftest(self):
        target = "tests/Ravia.Tools.Tests/M6c2aPackagingAndHotReloadTests.cs"
        orig = (ROOT / target).read_text(encoding="utf-8-sig")

        # Benign body-only edit -> 4 self-tests only.
        benign = self.compose_for(target, file_diffs={target: (orig, orig + "\n// harmless comment\n")})
        self.assertIn("validation.test-sources", self.ids(benign))
        self.assertNotIn("validation.selftest", self.ids(benign))

        # Repo-path-changing edit -> full validation.selftest (folding validation.test-sources).
        path_edit = orig + '\n// helper\nstatic class _X { string P = "src/Ravia.Fx/Ravia.Fx.csproj"; }\n'
        p_path = self.compose_for(target, file_diffs={target: (orig, path_edit)})
        self.assertIn("validation.selftest", self.ids(p_path))
        self.assertNotIn("validation.test-sources", self.ids(p_path))

        # Modifying an existing ProcessStartInfo constructor statement -> full validation.selftest.
        proc_mod = orig.replace('new ProcessStartInfo("python3")', 'new ProcessStartInfo("python3.12")', 1)
        self.assertNotEqual(orig, proc_mod)
        p_mod = self.compose_for(target, file_diffs={target: (orig, proc_mod)})
        self.assertIn("validation.selftest", self.ids(p_mod))
        self.assertNotIn("validation.test-sources", self.ids(p_mod))

        # Object-initializer property mutation on ProcessStartInfo -> full validation.selftest.
        init_mod = orig.replace("UseShellExecute = false,", 'UseShellExecute = false,\n            WorkingDirectory = outDir,', 1)
        self.assertNotEqual(orig, init_mod)
        p_init = self.compose_for(target, file_diffs={target: (orig, init_mod)})
        self.assertIn("validation.selftest", self.ids(p_init))
        self.assertNotIn("validation.test-sources", self.ids(p_init))

        # Post-construction ArgumentList mutation on ProcessStartInfo variable -> full validation.selftest.
        arg_mod = orig.replace("psi.ArgumentList.Add(pyPath);", 'psi.ArgumentList.Add(pyPath);\n        psi.ArgumentList.Add("--extra");', 1)
        self.assertNotEqual(orig, arg_mod)
        p_arg = self.compose_for(target, file_diffs={target: (orig, arg_mod)})
        self.assertIn("validation.selftest", self.ids(p_arg))
        self.assertNotIn("validation.test-sources", self.ids(p_arg))

        # Call-site edit to local process wrapper RunPythonAudit(...) -> full validation.selftest.
        wrap_mod = orig.replace("RunPythonAudit(pyPath, outDir, ver, binDir, repoRoot)",
                                'RunPythonAudit(pyPath, outDir, "0.2.0", binDir, repoRoot)', 1)
        self.assertNotEqual(orig, wrap_mod)
        p_wrap = self.compose_for(target, file_diffs={target: (orig, wrap_mod)})
        self.assertIn("validation.selftest", self.ids(p_wrap))
        self.assertNotIn("validation.test-sources", self.ids(p_wrap))

        # Object-initializer FileName edit inside Ravia.Integration.Tests (BUILDING_SUITE) -> full validation.selftest.
        int_test = "tests/Ravia.Integration.Tests/LaneEM9IsolatedBuildsAndNativeModesTests.cs"
        int_orig = (ROOT / int_test).read_text(encoding="utf-8-sig")
        int_init = int_orig.replace("WorkingDirectory = workingDir,", 'FileName = "cargo",\n            WorkingDirectory = workingDir,', 1)
        self.assertNotEqual(int_orig, int_init)
        p_int_init = self.compose_for(int_test, file_diffs={int_test: (int_orig, int_init)})
        self.assertIn("validation.selftest", self.ids(p_int_init))
        self.assertNotIn("validation.test-sources", self.ids(p_int_init))

        # Reader class rename, split-variable Path.Combine, and backslash relative paths (Finding 4).
        reader_file = "tests/Ravia.Tools.Tests/AndroidListenerLifetimeTests.cs"
        reader_orig = (ROOT / reader_file).read_text(encoding="utf-8-sig")
        reader_ren = reader_orig.replace("class AndroidListenerLifetimeTests", "class AndroidListenerRenamedTests", 1)
        self.assertNotEqual(reader_orig, reader_ren)
        p_ren = self.compose_for(reader_file, file_diffs={reader_file: (reader_orig, reader_ren)})
        self.assertIn("validation.selftest", self.ids(p_ren))

        split_before = 'public class SplitTests { [Fact] public void A() { var d = Path.Combine(r, "tools"); var p = Path.Combine(d, "pack-nuget.sh"); } }\n'
        split_after = split_before.replace("pack-nuget.sh", "verify-nuget-feed.sh")
        p_split = self.compose_for(reader_file, file_diffs={reader_file: (split_before, split_after)})
        self.assertIn("validation.selftest", self.ids(p_split))

        bs_before = 'public class BsTests { [Fact] public void A() { var p = Path.Combine(d, @"Ravia.Fx\\Ravia.Fx.csproj"); } }\n'
        bs_after = bs_before.replace("Ravia.Fx", "Ravia.Lottie")
        p_bs = self.compose_for(reader_file, file_diffs={reader_file: (bs_before, bs_after)})
        self.assertIn("validation.selftest", self.ids(p_bs))

        # Adding a second Process.Start in a file already containing Process -> full validation.selftest.
        second_proc = orig + '\nstatic class _Y { void Run() { Process.Start("echo", "ok"); } }\n'
        p_sec = self.compose_for(target, file_diffs={target: (orig, second_proc)})
        self.assertIn("validation.selftest", self.ids(p_sec))
        self.assertNotIn("validation.test-sources", self.ids(p_sec))

        # Adding Process.Start to a plain test file without prior Process -> full validation.selftest.
        plain = "tests/Ravia.Controls.Tests/RadioButtonStateTests.cs"
        plain_orig = (ROOT / plain).read_text(encoding="utf-8-sig")
        p_plain_benign = self.compose_for(plain, file_diffs={plain: (plain_orig, plain_orig + "\n// ok\n")})
        self.assertIn("validation.test-sources", self.ids(p_plain_benign))
        self.assertNotIn("validation.selftest", self.ids(p_plain_benign))
        p_plain_proc = self.compose_for(
            plain, file_diffs={plain: (plain_orig, plain_orig + '\n//\nclass _P { void R() { Process.Start("echo"); } }\n')},
        )
        self.assertIn("validation.selftest", self.ids(p_plain_proc))
        self.assertNotIn("validation.test-sources", self.ids(p_plain_proc))

        # Added & deleted plain vs risky test files.
        new_file = "tests/Ravia.Controls.Tests/NewPlainTests.cs"
        p_add_plain = self.compose_for(new_file, file_diffs={new_file: (None, "public class NewPlainTests { [Fact] public void A() {} }\n")})
        self.assertIn("validation.test-sources", self.ids(p_add_plain))
        self.assertNotIn("validation.selftest", self.ids(p_add_plain))

        p_add_risky = self.compose_for(new_file, file_diffs={new_file: (None, 'public class NewPlainTests { string X = "tools/pack-nuget.sh"; }\n')})
        self.assertIn("validation.selftest", self.ids(p_add_risky))
        self.assertNotIn("validation.test-sources", self.ids(p_add_risky))

        p_del_plain = self.compose_for(plain, file_diffs={plain: (plain_orig, None)})
        self.assertIn("validation.test-sources", self.ids(p_del_plain))
        self.assertNotIn("validation.selftest", self.ids(p_del_plain))

        p_del_risky = self.compose_for(target, file_diffs={target: (orig, None)})
        self.assertIn("validation.selftest", self.ids(p_del_risky))
        self.assertNotIn("validation.test-sources", self.ids(p_del_risky))

        # Full escalation drops validation.test-sources (covered_by validation.selftest) and validation.boundaries (covered_by ci.full).
        p_full = self.compose_for(plain, "Directory.Build.props", file_diffs={plain: (plain_orig, plain_orig + "\n// ok\n")})
        self.assertEqual("full", p_full["mode"])
        self.assertNotIn("validation.test-sources", self.ids(p_full) | self.ids(p_full, "integration_extras"))
        self.assertNotIn("validation.boundaries", self.ids(p_full) | self.ids(p_full, "integration_extras"))
        self.assertIn("validation.selftest", self.ids(p_full, "integration_extras"))

    def test_observer_stays_uncompiled_despite_validation_test_sources(self):
        obs = "tests/SurfaceTimeoutVerification/Shared/Observer.cs"
        orig = (ROOT / obs).read_text(encoding="utf-8-sig")
        plan = self.compose_for(obs, file_diffs={obs: (orig, orig + "\n// comment\n")})
        self.assertIn("validation.test-sources", self.ids(plan))
        self.assertEqual([obs], choice.uncompiled(plan, self.manifest, ROOT))

    def test_validation_test_sources_command_runs_under_clean_env(self):
        item = self.manifest["checks"]["validation.test-sources"]
        proc = subprocess.run(
            item["command"],
            cwd=ROOT / item["cwd"],
            env=runner.clean_env(os.environ),
            capture_output=True, text=True,
        )
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        self.assertIn("OK", proc.stderr)


class Step1CliEndToEndTests(unittest.TestCase):
    """Verify planner.plan() loads prior_tree for additive modules.json and tests/**/*.cs edits."""

    def setUp(self):
        self.repo = Repo(self)
        self.manifest_data = {
            "schema_version": 1, "solution": "All.slnx", "full": ["ci.full"],
            "full_integration": ["validation.selftest", "int.extra"],
            "graph": {},
            "templates": {"format": "fmt.managed", "build": "build.strict"},
            "checks": [
                {"id": "ci.full", "stage": "full", "command": ["make", "ci"]},
                {"id": "fmt.managed", "command": ["dotnet", "format", "{subject}", "{files}"]},
                {"id": "build.strict", "command": ["dotnet", "build", "{subject}"]},
                {"id": "validation.selftest", "command": ["make", "baseline-test"], "tools": ["python3"]},
                {"id": "validation.boundaries", "command": ["make", "check-boundaries"], "tools": ["python3"],
                 "covered_by": "ci.full"},
                {"id": "validation.test-sources", "command": ["python3", "-c", "pass"],
                 "inputs": ["tests/**/*.cs"], "within": "validation.selftest", "covered_by": "validation.selftest"},
                {"id": "test.app", "suite": True, "command": ["dotnet", "test", "tests/App.Tests/App.Tests.csproj"],
                 "projects": ["tests/App.Tests/App.Tests.csproj"]},
                {"id": "int.extra", "stage": "integration", "command": ["make", "extra"]},
                {"id": "doc.check", "command": ["make", "doc-check"]},
            ],
            "modules": [
                {"id": "app", "inputs": ["src/App/**"], "projects": ["src/App/App.csproj"], "checks": ["doc.check"]},
                {"id": "app-tests", "inputs": ["tests/App.Tests/**"],
                 "projects": ["tests/App.Tests/App.Tests.csproj"]},
                {"id": "rules", "inputs": ["tools/validation/**", "All.slnx"],
                 "checks": ["validation.selftest"], "escalate": "The validation rules changed"},
            ],
        }
        self.repo.write(MANIFEST_PATH, json.dumps(self.manifest_data, indent=2) + "\n")
        self.repo.write("All.slnx", '<Solution><Project Path="src/App/App.csproj" />'
                        '<Project Path="tests/App.Tests/App.Tests.csproj" /></Solution>\n')
        self.repo.write("src/App/App.csproj", '<Project Sdk="Microsoft.NET.Sdk" />\n')
        self.repo.write("src/App/App.cs", "class App;\n")
        self.repo.write("tests/App.Tests/App.Tests.csproj",
                        '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
                        '<ProjectReference Include="../../src/App/App.csproj" /></ItemGroup></Project>\n')
        self.repo.write("tests/App.Tests/AppTests.cs", "public class AppTests { [Fact] public void A() {} }\n")
        self.base = self.repo.commit()

    def test_cli_plan_loads_prior_tree_for_additive_manifest_and_test_edits(self):
        # 1. Additive modules.json edit via real planner.plan() -> mode affected!
        m2 = copy.deepcopy(self.manifest_data)
        m2["modules"][0]["integration"] = ["int.extra"]
        self.repo.write(MANIFEST_PATH, json.dumps(m2, indent=2) + "\n")
        p_add = planner.plan(self.repo.root, self.base)
        self.assertEqual("affected", p_add["mode"], p_add["escalations"])
        self.assertEqual({"validation.boundaries", "validation.selftest"}, {c["check"] for c in p_add["checks"]})
        self.assertEqual({"int.extra"}, {c["check"] for c in p_add["integration_extras"]})
        self.assertEqual([], choice.uncompiled(p_add, planner.load_manifest(self.repo.root), self.repo.root))

        # 2. Reset, then benign tests/**/*.cs edit via real planner.plan() -> validation.test-sources!
        self.repo.git("reset", "--hard", "-q", self.base)
        self.repo.write("tests/App.Tests/AppTests.cs", "public class AppTests { [Fact] public void A() { /* ok */ } }\n")
        p_benign = planner.plan(self.repo.root, self.base)
        self.assertEqual("affected", p_benign["mode"])
        self.assertEqual({"fmt.managed", "test.app", "validation.test-sources"}, {c["check"] for c in p_benign["checks"]})

        # 3. Repo-path-changing edit via real planner.plan() -> validation.selftest!
        self.repo.write("tests/App.Tests/AppTests.cs",
                        'public class AppTests { [Fact] public void A() { _ = "src/App/App.cs"; } }\n')
        p_path = planner.plan(self.repo.root, self.base)
        self.assertEqual("affected", p_path["mode"])
        self.assertEqual({"fmt.managed", "test.app", "validation.selftest"}, {c["check"] for c in p_path["checks"]})


if __name__ == "__main__":
    unittest.main()
