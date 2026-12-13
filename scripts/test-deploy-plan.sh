#!/bin/bash
set -euo pipefail
script_dir=$(cd "$(dirname "$0")" && pwd)
actual=$(mktemp "${TMPDIR:-/tmp}/reverie-plan.XXXXXX")
trap 'rm -f "$actual"' EXIT
count=0
for loaded in 0 1; do
    for disabled in 0 1; do
        for running in 0 1; do
            state="loaded=$loaded,disabled=$disabled,running=$running"
            for path in success place health; do
                printf '# original %s; path %s\n' "$state" "$path" >> "$actual"
                args=("$script_dir/deploy.sh" '/nonexistent/candidate.app' --plan-only --state "$state")
                if [[ $path != success ]]; then args+=(--fail-at "$path"); fi
                /bin/bash "${args[@]}" >> "$actual"
                count=$((count + 1))
            done
        done
    done
done
state=loaded=0,disabled=0,running=0
printf '# original %s; path health; --enable-autostart\n' "$state" >> "$actual"
/bin/bash "$script_dir/deploy.sh" '/nonexistent/candidate.app' --enable-autostart \
    --plan-only --state "$state" --fail-at health >> "$actual"
count=$((count + 1))
# Static, independently derived oracle. Never regenerate it from deploy.sh output.
diff -u "$script_dir/deploy-plan.expected" "$actual"
echo "PASS: $count deployment plan cases"

# Execute the real planner, executor and EXIT recovery with an in-memory system.
# HEALTH_CHECK keeps failing even for the restored bundle: presentation failures
# must never prevent disabled/loaded/running restoration. No launchctl/app writes.
recovery_count=0
for loaded in 0 1; do
    for disabled in 0 1; do
        for running in 0 1; do
            for enable in 0 1; do
                state="loaded=$loaded,disabled=$disabled,running=$running"
                set +e
                (
                    source "$script_dir/deploy.sh"
                    original=$state
                    target=$original
                    if [[ $enable == 1 ]]; then target=loaded=1,disabled=0,running=1; fi
                    mock_loaded=$loaded mock_disabled=$disabled mock_running=$running
                    bundle=old recovery_armed=0 actual_loaded=0 current_step=SETUP
                    stage= install=mock-install previous=mock-previous
                    run_step() {
                        local action=$1 detail=${2:-}
                        current_step=$action
                        echo "$action${detail:+ $detail}"
                        case $action in
                            VERIFY_CANDIDATE|RECORD_STATE|REMOVE_NEW) ;;
                            ARM_RECOVERY) recovery_armed=1 ;;
                            MOVE_ASIDE) bundle=aside ;;
                            CHECK_LOADED) actual_loaded=$mock_loaded ;;
                            BOOTOUT) mock_loaded=0; mock_running=0 ;;
                            KILL_LEFTOVER|QUIT_APP) mock_running=0 ;;
                            PLACE_CANDIDATE) bundle=new ;;
                            RESTORE_PREV) bundle=old ;;
                            ENABLE) mock_disabled=0 ;;
                            DISABLE) mock_disabled=1 ;;
                            BOOTSTRAP) mock_loaded=1; mock_running=1 ;;
                            OPEN) mock_running=1 ;;
                            HEALTH_CHECK) return 1 ;;
                            WAIT_RUNNING) [[ $mock_running == 1 ]] || return 1 ;;
                            VERIFY_STATE)
                                [[ "loaded=$mock_loaded,disabled=$mock_disabled,running=$mock_running" == "$detail" ]] || return 1
                                if [[ $bundle == old && $detail == "$original" ]]; then echo 'RECOVERY_STATE_VERIFIED'; fi
                                ;;
                            *) return 2 ;;
                        esac
                    }
                    trap 'on_exit $?' EXIT
                    plan=$(plan_deployment "$original" "$target" none)
                    execute_plan "$plan"
                ) > "$actual" 2>&1
                result=$?
                set -e
                if [[ $result != 1 ]] || ! /usr/bin/grep -qx RECOVERY_STATE_VERIFIED "$actual" \
                    || ! /usr/bin/grep -q '^Original bundle/state restored:' "$actual" \
                    || /usr/bin/grep -q 'Recovery failed' "$actual"; then
                    echo "FAIL recovery: $state enable-autostart=$enable" >&2
                    cat "$actual" >&2
                    exit 1
                fi
                recovery_count=$((recovery_count + 1))
            done
        done
    done
done
echo "PASS: $recovery_count health-failure EXIT recovery executions (bundle + loaded/disabled/running restored)"
/usr/bin/swift "$script_dir/check-window.swift" --self-test
