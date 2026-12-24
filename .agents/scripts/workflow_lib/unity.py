"""Known command policies and Unity Pipeline response validation."""

from __future__ import annotations

import json
from pathlib import Path
import re
import time

from .core import WorkflowError, blocked, consume_approval, digest, make_plan


READ_ONLY = frozenset({
    "editor status", "scene list_open", "scene get_hierarchy", "build get_settings",
    "build.target list", "build list_profiles", "test list", "test status", "script recompile_status",
    "settings.player get", "settings.audio get", "settings.graphics get", "settings.input get",
    "settings.physics get", "settings.quality get", "settings.tags_layers get", "settings.time get",
    "console get", "diagnostics get_performance", "authoring get_root", "gameobject get_selection",
    "asset find", "gameobject find", "component get_properties", "component get_fields",
    "asset get_import_settings", "material get_properties", "material list_shaders", "material get_shader_properties",
    "animation.clip get", "animation.animator get_controller", "animation.timeline get", "lighting get_settings",
    "navmesh get_settings", "build status", "build.target switch_status", "package list",
    "package status", "lighting bake_status", "navmesh bake_status", "occlusion bake_status",
    "pipeline list_commands", "pipeline progress", "console status",
})

# Explicit catalog, not a prefix heuristic. Only implemented return/poll contracts are admitted.
MUTATIONS = {
    "asset delete": {"dry-run": True, "confirm": True, "poll": None},
    "settings.player set": {"dry-run": True, "confirm": True, "poll": None},
    "build set_settings": {"dry-run": True, "confirm": True, "poll": None},
    "build run": {"dry-run": True, "confirm": True, "poll": "build status"},
}

RESERVED = {"project-path", "project_path", "runtime", "runtime-path", "runtime_path",
            "port", "pid", "instance",
            "format", "json", "confirm", "dry_run", "dry-run", "non-interactive", "non_interactive", "timeout",
            "fields", "verbose", "omit-nulls", "omit_nulls", "host", "token", "no-log-proxy", "no_log_proxy",
            "result-only", "result_only", "detach", "wait"}

STATUS_QUERIES = frozenset({
    "editor status", "test status", "script recompile_status", "build status", "build.target switch_status",
    "package status", "lighting bake_status", "navmesh bake_status", "occlusion bake_status",
    "console get", "console status", "pipeline progress", "pipeline list_commands",
})


def validate_parameters(parameters):
    if not isinstance(parameters, dict):
        raise WorkflowError("Parameters must be a JSON object.")
    for key in parameters:
        if (not isinstance(key, str) or key.lower() in RESERVED
                or not re.fullmatch(r"[A-Za-z][A-Za-z0-9_-]*", key)):
            raise WorkflowError(f"Reserved or invalid parameter: {key}")
    return parameters


def validate_mutation_parameters(command, parameters):
    validate_parameters(parameters)
    if command == "build run":
        for key in ("target", "output-path"):
            if not isinstance(parameters.get(key), str) or not parameters[key].strip():
                raise WorkflowError(f"Build preview requires an explicit nonempty {key}.")
        scenes = parameters.get("scenes")
        if (not isinstance(scenes, list) or not scenes
                or any(not isinstance(scene, str) or not scene.strip() for scene in scenes)):
            raise WorkflowError("Build preview requires explicit scenes as a nonempty array of scene paths.")
    return parameters


def validate_mutation_preview(command, value, parameters):
    if command == "build run" and (not isinstance(value, dict) or value.get("status") != "dry_run"
            or value.get("valid") is not True or value.get("validationErrors", []) != []
            or value.get("target") != parameters["target"] or value.get("scenes") != parameters["scenes"]):
        raise WorkflowError("Build dry-run validation did not pass: " + json.dumps(value, ensure_ascii=False))
    return value


def decode_response(text):
    """Read Pipeline JSON/NDJSON and CLI/HTTP envelopes without losing domain payloads."""
    if not isinstance(text, str) or not text.strip():
        raise WorkflowError("CLI returned no verifiable JSON result; inspect command evidence.")
    try:
        current = json.loads(text.lstrip("\ufeff"))
    except ValueError:
        try:
            records = [json.loads(line) for line in text.lstrip("\ufeff").splitlines() if line.strip()]
        except ValueError as exc:
            raise WorkflowError("CLI did not return JSON/NDJSON; inspect command evidence.") from exc
        return [_unwrap_response(record) for record in records]
    return _unwrap_response(current)


def _unwrap_response(current):
    # CLI envelope -> Pipeline envelope -> JSON-string status. Never search arbitrary asset data.
    for _ in range(6):
        if isinstance(current, str):
            try:
                parsed = json.loads(current)
            except ValueError:
                return current
            current = parsed
            continue
        if not isinstance(current, dict):
            return current
        if current.get("status") == "busy":
            blocked("Operation is busy: " + json.dumps(current, ensure_ascii=False))
        if current.get("success") is False or current.get("Success") is False:
            raise WorkflowError("Command/business failure: " + json.dumps(current, ensure_ascii=False))
        if current.get("status") in ("error", "failed", "cancelled"):
            raise WorkflowError("Operation did not succeed: " + json.dumps(current, ensure_ascii=False))
        if current.get("errors", current.get("Errors")) or current.get("error") or current.get("Error"):
            raise WorkflowError("Command returned errors: " + json.dumps(current, ensure_ascii=False))
        payload_keys = ("summary", "Summary", "statusPath", "StatusPath", "tests", "Tests", "results", "Results")
        if "data" in current and ("success" in current or "command" in current):
            current = current["data"]
        elif ("result" in current and ("success" in current or "command" in current or "executionTimeMs" in current)
              and not any(key in current for key in payload_keys)):
            current = current["result"]
        else:
            return current
    raise WorkflowError("Unexpectedly deep response envelope.")


def parse_instances(text, project, require_ready=True):
    data = decode_response(text)
    if not isinstance(data, dict) or not isinstance(data.get("instances"), list):
        blocked("Unknown CLI status schema; do not guess the selected project.")
    instances = data["instances"]
    if len(instances) != 1 or data.get("count", len(instances)) != 1:
        blocked(f"Expected exactly one project instance; received {len(instances)}.")
    instance = instances[0]
    actual = instance.get("projectPath")
    if not actual and isinstance(instance.get("project"), dict):
        actual = instance["project"].get("path")
    if not actual and isinstance(instance.get("project"), str):
        actual = instance["project"]
    if not actual or Path(actual).resolve() != Path(project).resolve():
        blocked("CLI instance project does not match the requested absolute project path.")
    state = instance.get("state", instance.get("status"))
    if isinstance(state, dict):
        state = state.get("status")
    if not state or (require_ready and state != "ready"):
        blocked(f"Editor is not ready ({state!r}); wait for compilation/import/testing to finish.")
    return instance


def command_catalog(value):
    if isinstance(value, dict):
        for key in ("commands", "tools"):
            if isinstance(value.get(key), list):
                value = value[key]
                break
        else:
            if "result" in value:
                return command_catalog(value["result"])
            blocked("Unrecognized command discovery schema; inspect the registered capabilities.")
    if not isinstance(value, list):
        blocked("Unrecognized command discovery schema; inspect the registered capabilities.")
    catalog = {}
    for item in value:
        if not isinstance(item, dict):
            blocked("Invalid command catalog entry.")
        name = item.get("command")
        if not name:
            short_name, group = item.get("name"), item.get("group")
            name = f"{group} {short_name}" if group and short_name else short_name
        if not isinstance(name, str) or not name.strip():
            blocked("Command catalog entry lacks its command identity.")
        if name in catalog:
            blocked(f"Duplicate command identity in discovery: {name}")
        catalog[name] = item
    if not catalog:
        blocked("No commands registered in this project.")
    return catalog


def command_names(value):
    return set(command_catalog(value))


def validate_editor_status(value, project):
    if not isinstance(value, dict):
        blocked("Editor status lacks a verifiable state.")
    actual = value.get("projectPath")
    if not actual or Path(actual).resolve() != Path(project).resolve():
        blocked("Editor status project differs from the requested absolute project path.")
    if value.get("compiling") is not False or value.get("domainReloadInProgress") is not False:
        blocked("Editor compilation/import/domain reload is active or not verifiable.")
    if value.get("status") not in ("ready", "playing"):
        blocked(f"Editor cannot start a new operation ({value.get('status')!r}).")
    return value


def test_listing(value, mode, query, filter_type):
    tests = value.get("tests", value.get("Tests")) if isinstance(value, dict) else value
    if not isinstance(tests, list):
        raise WorkflowError("Test listing lacks individual test identities.")
    expected_mode = {"editor": "EditMode", "playmode": "PlayMode"}[mode]
    names = []
    for test in tests:
        if not isinstance(test, dict):
            raise WorkflowError("Invalid test listing record.")
        name = test.get("fullName", test.get("FullName", ""))
        test_mode = test.get("mode", test.get("Mode", ""))
        explicit = test.get("explicit", test.get("Explicit", False))
        categories = test.get("categories", test.get("Categories", [])) or []
        value = {"testName": name, "assembly": test.get("assembly", test.get("Assembly", "")),
                 "category": ""}[filter_type]
        matches = (any(query.lower() == category.lower() for category in categories) if filter_type == "category"
                   else query.lower() in value.lower())
        if not explicit and test_mode.lower() == expected_mode.lower() and matches:
            names.append(name)
    if not names:
        blocked(f"No runnable {mode} tests match {filter_type}={query!r}.")
    return set(names)


def test_status_stamp(project):
    # Pipeline clears the previous status synchronously before an accepted async run returns.
    try:
        stat = (project / "Temp/pipeline_test_status.json").stat()
    except FileNotFoundError:
        return None
    return stat.st_ino, stat.st_mtime_ns


def validate_test_result(value, expected_names):
    if not isinstance(value, dict) or value.get("status") != "completed":
        raise WorkflowError("Tests have not reached a completed state.")
    summary = value.get("summary", {})
    fields = ("total", "passed", "failed", "skipped", "inconclusive")
    if any(type(summary.get(key)) is not int or summary[key] < 0 for key in fields):
        raise WorkflowError("Invalid test summary.")
    if summary["total"] == 0 or summary["passed"] == 0:
        raise WorkflowError("Zero executed/passed tests, or all tests skipped.")
    if summary["failed"] or summary["inconclusive"]:
        raise WorkflowError("Tests failed or were inconclusive.")
    if summary["total"] != sum(summary[key] for key in fields[1:]):
        raise WorkflowError("Test summary counts are inconsistent.")
    results = value.get("results", [])
    if not isinstance(results, list) or len(results) != summary["total"]:
        raise WorkflowError("Test result list/count mismatch.")
    actual_counts = {"passed": 0, "failed": 0, "skipped": 0, "inconclusive": 0}
    for item in results:
        status = str(item.get("status", item.get("Status", ""))).lower()
        if status not in actual_counts:
            raise WorkflowError("Unknown individual test outcome.")
        actual_counts[status] += 1
    if any(summary[key] != count for key, count in actual_counts.items()):
        raise WorkflowError("Individual test outcomes disagree with the summary.")
    names = {item.get("fullName", item.get("FullName", item.get("name", item.get("Name"))))
             for item in results if isinstance(item, dict)}
    if names != expected_names or summary["total"] != len(expected_names):
        raise WorkflowError("Test identities/count differ from the selected discovery set; stale or changed result.")
    return summary


class Unity:
    def __init__(self, run):
        self.run = run
        self.context = run.context
        self.capabilities = None
        self.catalog = None

    def raw(self, arguments, timeout=45, mutating=False):
        if not self.context.cli.is_file():
            blocked(f"Unity CLI is missing: {self.context.cli}")
        if arguments[0] == "command":
            arguments = ["command", "--result-only", *arguments[1:]]
        result = self.run.execute(
            [self.context.cli, *arguments, "--format", "json", "--non-interactive", "--no-log-proxy"],
            timeout=timeout, mutating=mutating,
        )
        if result.returncode:
            if result.returncode == 14:
                suffix = " Mutation outcome is unknown; inspect state, do not replay." if mutating else ""
                blocked("Unity CLI operation timed out; see command evidence." + suffix)
            if result.returncode == 6 and arguments[0] == "status" and not mutating:
                # A live Editor temporarily has no Pipeline endpoint during a PlayMode domain reload.
                try:
                    status = json.loads(result.stdout)
                except ValueError:
                    status = None
                if isinstance(status, dict) and status.get("command") == "status" and any(
                        isinstance(e, dict) and e.get("code") == "STATUS_PIPELINE_LOAD_PENDING"
                        for e in (status.get("errors") or [])):
                    blocked("Project Editor is loading Pipeline; wait for the existing operation.")
            # Connection errors are blockers, never a successful validation.
            if (result.returncode in (12, 17, 18)
                    or any(code in result.stdout + result.stderr for code in ("NO_INSTANCES", "UNREACHABLE", "CONNECTION", "ECONNREFUSED", "TIMEOUT",
                                                                            "502 Bad Gateway", "503 Service Unavailable"))):
                blocked("Unity CLI connection unavailable; see command evidence.")
            raise WorkflowError(f"Unity CLI exited with {result.returncode}; see command evidence.")
        return result.stdout

    def ready(self, require_ready=True):
        instance = parse_instances(self.raw(["status", "--project-path", str(self.context.project)]),
                                   self.context.project, require_ready)
        if require_ready:
            status = decode_response(self.raw(["command", "--project-path", str(self.context.project), "editor", "status"]))
            return {**instance, "editorStatus": validate_editor_status(status, self.context.project)}
        return instance

    def discover(self, require_ready=True):
        self.ready(require_ready)
        value = decode_response(self.raw(["command", "--project-path", str(self.context.project),
                                          "pipeline", "list_commands", "--detail", "full"]))
        self.catalog = command_catalog(value)
        self.capabilities = set(self.catalog)
        return sorted(self.capabilities)

    def describe(self, command):
        self.discover(require_ready=False)
        if command not in self.catalog:
            blocked(f"Command is not registered in this project: {command}")
        return self.catalog[command]

    def call(self, command, parameters=None, timeout=45, mutating=False):
        if self.capabilities is None:
            self.discover()
        if command not in self.capabilities:
            blocked(f"Command is not registered in this project: {command}")
        arguments = ["command", "--project-path", str(self.context.project),
                     "--timeout", str(timeout), *command.split()]
        for key, value in (parameters or {}).items():
            arguments.extend(["--" + key, json.dumps(value, ensure_ascii=False) if not isinstance(value, str) else value])
        output = self.raw(arguments, timeout=timeout + 5, mutating=mutating)
        if command == "test list" and output.strip() in ("", "null"):
            return []
        if (not output.strip() and command == "test run" and mutating
                and (parameters or {}).get("async-tests") is True):
            return None  # No records at launch; require fresh status evidence below.
        return decode_response(output)

    def query(self, command, parameters):
        validate_parameters(parameters)
        if command not in READ_ONLY:
            blocked(f"Not an audited read-only command: {command}")
        status_query = command in STATUS_QUERIES
        self.ready(require_ready=not status_query)
        if self.capabilities is None:
            self.discover(require_ready=not status_query)
        return self.call(command, parameters)

    def poll_operation(self, started, command, terminal, timeout):
        if not isinstance(started, dict) or "operation" not in started:
            return self.poll(command, terminal, timeout)
        # Pipeline 1.2 identifies the run twice. Only poll the audited command for that same id.
        operation = started["operation"]
        status = operation.get("status") if isinstance(operation, dict) else None
        if not isinstance(status, dict) or status.get("command") != command:
            blocked(f"Unexpected operation handle for {command}.")
        operation_id = operation.get("id")
        if (not isinstance(operation_id, str) or not operation_id.strip()
                or status.get("args") != {"id": operation_id}):
            blocked(f"Missing or inconsistent operation id for {command}.")
        return self.poll(command, terminal, timeout, operation_id=operation_id)

    def poll(self, command, terminal, timeout=300, interval=1, *, operation_id=None):
        deadline = time.monotonic() + timeout
        parameters = {"id": operation_id} if operation_id else None
        errors = 0
        while time.monotonic() < deadline:
            try:
                # Domain reload may reconnect to a restarted/other instance; rebind every observation.
                self.ready(require_ready=False)
                value = self.call(command, parameters, timeout=min(15, max(1, int(deadline - time.monotonic()))))
                errors = 0
            except WorkflowError as exc:
                if exc.status != "blocked":
                    raise
                errors += 1
                if errors > 5:
                    raise
                time.sleep(interval)
                continue
            if isinstance(value, dict) and value.get("status") == "superseded":
                blocked(f"Another operation superseded {command}. Do not replay it.")
            if isinstance(value, dict) and value.get("status") in terminal:
                if operation_id and value.get("id") != operation_id:
                    blocked(f"{command} returned a result for a different or unknown operation.")
                return value
            time.sleep(interval)
        blocked(f"Timed out polling {command}. Operation may still be active; do not replay it.")

    def recompile(self, timeout):
        self.ready()
        if self.call("test status").get("status") == "running":
            blocked("Another test run is active; compilation was not started.")
        started = self.call("script recompile", mutating=True)
        if not isinstance(started, dict) or started.get("status") not in ("resolving", "compiling", "completed", "up_to_date"):
            blocked("Compilation start not acknowledged; retained results cannot establish success.")
        try:
            value = (started if started["status"] == "completed" else
                     self.poll_operation(started, "script recompile_status", {"completed", "up_to_date"}, timeout))
        except WorkflowError:
            # Import/asmdef errors can prevent compilation callbacks entirely.
            # Collect the read-only console without hiding the original incomplete operation.
            try:
                self.call("console get")
            except WorkflowError:
                pass
            raise
        if not isinstance(value.get("failed"), bool) or not isinstance(value.get("compilationFailed"), bool):
            blocked("Compilation result lacks the current failure-state evidence.")
        native_failure = value.get("compilationFailed") and value.get("status") != "completed"
        if (value.get("success") is False or value.get("failed") or native_failure
                or value.get("hasErrors") or value.get("errorCount", 0)):
            raise WorkflowError("Editor compilation reported errors.")
        self.ready()
        self.discover()
        logs = self.call("console get")
        return {"compilation": value, "console": logs}

    def tests(self, mode, query, filter_type, timeout):
        self.ready()
        expected = test_listing(self.call("test list", {"mode": mode}), mode, query, filter_type)
        before = self.call("test status")
        if isinstance(before, dict) and before.get("status") == "running":
            blocked("Another test run is active.")
        self.ready()
        previous_stamp = test_status_stamp(self.context.project)
        started = self.call("test run", {"mode": mode, "filter": query, "filter-type": filter_type,
                                        "async-tests": True}, mutating=True)
        if isinstance(started, dict) and started.get("status") == "completed":
            summary = validate_test_result(started, expected)
            return {"mode": mode, "filter": query, "summary": summary, "results": started["results"]}
        if started is not None and started != [] and not (isinstance(started, dict) and "operation" in started):
            if not isinstance(started, dict) or started.get("result", started.get("Result")) != "running":
                blocked("Async test start was not acknowledged; do not accept the last retained result.")
            if started.get("mode", started.get("Mode")) != {"editor": "EditMode", "playmode": "PlayMode"}[mode]:
                blocked("Async test acknowledgement differs from the requested test mode.")
        value = self.poll_operation(started, "test status", {"completed"}, timeout)
        if started is None or started == []:
            stamp = test_status_stamp(self.context.project)
            if stamp is None or stamp == previous_stamp:
                blocked("The async command returned no records and no fresh test status file was observed.")
        summary = validate_test_result(value, expected)
        return {"mode": mode, "filter": query, "summary": summary, "results": value["results"]}

    def preview(self, command, parameters, inputs=()):
        validate_mutation_parameters(command, parameters)
        if command not in MUTATIONS:
            blocked(f"Mutation policy/return contract not implemented: {command}")
        self.ready()
        policy = MUTATIONS[command]
        preview = self.call(command, {**parameters, "dry-run": True}) if policy["dry-run"] else {"staticOnly": True}
        validate_mutation_preview(command, preview, parameters)
        return make_plan(self.run, "unity", command, parameters, high_risk=True, inputs=inputs, preview=preview)

    def apply(self, plan, approval_file):
        if plan.get("kind") != "unity" or plan.get("command") not in MUTATIONS:
            blocked("Unsupported Unity mutation plan.")
        validate_mutation_parameters(plan["command"], plan["parameters"])
        self.ready()
        self.discover()
        command = plan["command"]
        if command not in self.capabilities:
            blocked(f"Missing capability: {command}")
        current_preview = self.call(command, {**plan["parameters"], "dry-run": True})
        validate_mutation_preview(command, current_preview, plan["parameters"])
        if digest(current_preview) != digest(plan.get("preview")):
            blocked("Editor preview changed since authorization; inspect the new state and authorize a fresh preview.")
        self.ready()
        consume_approval(self.run, plan, approval_file)
        result = self.call(command, {**plan["parameters"], "confirm": True, "dry-run": False}, mutating=True)
        poll = MUTATIONS[command]["poll"]
        if poll:
            if not isinstance(result, dict) or result.get("status") != "queued":
                raise WorkflowError("Build was not queued.")
            final = self.poll(poll, {"completed"}, 1800)
            if final.get("buildId") != result.get("buildId") or not final.get("buildId"):
                raise WorkflowError("Build result does not match the submitted operation.")
            if final.get("result") != "Succeeded":
                raise WorkflowError("Player build did not succeed.")
            return final
        return result
