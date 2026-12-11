#!/usr/bin/env bash
# Stop 훅: 기능 코드가 작업 트리에서 바뀌었는데 README.md 와 docs/*.md 가 그대로면, 마무리 전에 문서 갱신을 한 번 알린다.
# 같은 변경에 대해서는 다시 알리지 않는다(변경 지문을 .git/readme-check 에 둔다). Windows 는 Git Bash 로 돈다.
input=$(cat)
if printf '%s' "$input" | grep -Eq '"stop_hook_active"[[:space:]]*:[[:space:]]*true'; then
  exit 0
fi
cd "${CLAUDE_PROJECT_DIR:-.}" 2>/dev/null || exit 0
git rev-parse --is-inside-work-tree >/dev/null 2>&1 || exit 0

# 기능 코드: 설치 도구, 기기에 들어가는 패치, 덱 앱, Mac 프로그램. 시험 코드(builder/native/Tf.Tests)는 넣지 않는다.
paths=(builder/native/Tf builder/patches kiosk/app/src/main macos/Sources macos/Package.swift)
changed=$(git status --porcelain -- "${paths[@]}")
[ -n "$changed" ] || exit 0
[ -z "$(git status --porcelain -- README.md 'docs/*.md')" ] || exit 0

stamp="$(git rev-parse --git-dir)/readme-check"
print=$({ printf '%s\n' "$changed"; git diff HEAD -- "${paths[@]}" 2>/dev/null; } | git hash-object --stdin)
[ "$(cat "$stamp" 2>/dev/null)" = "$print" ] && exit 0
printf '%s\n' "$print" > "$stamp"

{
  echo "기능 코드가 바뀌었는데 README.md 와 docs/ 문서는 그대로입니다."
  printf '%s\n' "$changed" | head -20
  echo "CLAUDE.md 의 'README 갱신 규칙' 표에서 해당하는 문서를 찾아 고치세요."
  echo "문서에 드러나지 않는 변경(내부 리팩터링, 시험만 바꿈 등)이면 그렇다고 밝히고 마무리하면 됩니다."
} >&2
exit 2
