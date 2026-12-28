# Leak scan shared by the hooks. Sourced, not run: the caller sets hook (its name in messages) and reads fail.
# Text to scan goes into one file per path class, with a parallel file that holds the label of each line:
#   n  full pattern set (project files, messages)
#   v  vendored Spec Kit text: the "(v)" patterns are skipped
#   r  files that document the patterns: deny-list only
#   g  the two word lists of the translation gate: generic patterns only
root=$(git rev-parse --show-toplevel)
generic="$root/.githooks/leak-patterns.txt"        # tracked: one pattern per line, "(v) " and "(w) " prefixes kept
deny="$(git rev-parse --git-common-dir)/info/leak-denylist"   # local, optional
forbidden='^(\.archive|\.experiments|\.remember|\.idea|\.git-rewrite|spikes|\.specify/workflows/runs)/|(^|/)\.env$|settings\.local\.json$|\.bundle$'
fail=0
tmp=$(mktemp -d) || exit 1
trap 'rm -rf "$tmp"' EXIT
for c in n v r g; do : > "$tmp/$c.lines"; : > "$tmp/$c.labels"; done
: > "$tmp/paths"; : > "$tmp/paths.labels"

# Reads a patch on stdin and files each added line under the class of its path, labelled with the path.
# In diff-tree --stdin output the label starts with the commit id; "--raw" lines add the changed paths to "paths".
split_patch() {
  awk -v d="$tmp" '
    BEGIN { c = "n" }
    function cls(f) {
      if (f == "AGENTS.md" || f ~ /^\.githooks\//) return "r"
      if (f ~ /^src\/LabRadio\.Director\.Host\/Gate\/Data\/(common-words|japanese-names)\.txt$/) return "g"
      if (f == ".specify/memory/constitution.md" || f ~ /^\.specify\/(templates\/overrides|bugs)\//) return "n"
      if (f ~ /^\.specify\// || f ~ /^\.claude\/skills\/speckit-.*\//) return "v"
      return "n"
    }
    function unquote(f) { if (f ~ /^".*"$/) f = substr(f, 2, length(f) - 2); return f }
    /^[0-9a-f]+( \(from [0-9a-f]+\))?$/ && length($1) >= 40 { commit = $1 " "; next }
    /^:/ { if ($5 ~ /^[ACMRT]/) { f = unquote(substr($0, index($0, "\t") + 1)); print f >> (d "/paths"); print commit f >> (d "/paths.labels") } next }
    /^diff --git / { inhunk = 0; next }
    !inhunk && /^\+\+\+ / { f = unquote(substr($0, 5)); sub(/^b\//, "", f); c = cls(f); label = commit f; next }
    /^@@/ { inhunk = 1; next }
    inhunk && /^\+/ { print substr($0, 2) >> (d "/" c ".lines"); print label >> (d "/" c ".labels") }
  '
}

# Reads text on stdin into the full-pattern class, labelled $1; a line that starts with \001 sets the label of the lines after it.
add_text() {
  awk -v d="$tmp" -v label="$1" '
    /^\001/ { label = substr($0, 2); next }
    { print >> (d "/n.lines"); print label >> (d "/n.labels") }
  '
}

# Reads "grep -n" output on stdin and prints, once each, the labels of the matching lines from the label file $1.
hit_labels() {
  awk -F: -v f="$1" '{ want[$1] = 1; any = 1 } END { if (!any) exit; while ((getline l < f) > 0) if (++i in want && !seen[l]++) print l }'
}

# Checks the filed text against the generic patterns and the deny-list. Prints the label and the pattern, never the matching text.
scan() {
  local c p l warn lines
  for c in n v r g; do
    lines="$tmp/$c.lines"
    [ -s "$lines" ] || continue
    if [ "$c" != r ]; then
      while IFS= read -r p; do
        case "$p" in ''|'#'*) continue;; esac
        p=${p%%[[:space:]]#*}                       # drop trailing comment
        p="${p%"${p##*[![:space:]]}"}"              # trim trailing spaces
        warn=0; if [ "${p#\(w\) }" != "$p" ]; then warn=1; p=${p#\(w\) }; fi
        if [ "${p#\(v\) }" != "$p" ]; then [ "$c" = v ] && continue; p=${p#\(v\) }; fi
        grep -aiPq -- "$p" "$lines" || continue
        while IFS= read -r l; do
          if [ $warn -eq 1 ]; then echo "$hook: WARNING (review): $l matches: $p"
          else echo "$hook: $l matches generic pattern: $p"; fail=1; fi
        done < <(grep -naiP -- "$p" "$lines" | hit_labels "$tmp/$c.labels")
      done < "$generic"
    fi
    if [ "$c" != g ] && [ -f "$deny" ] && grep -aiEqf "$deny" "$lines"; then
      while IFS= read -r l; do
        echo "$hook: $l matches the local deny-list (value not shown)"; fail=1
      done < <(grep -naiEf "$deny" "$lines" | hit_labels "$tmp/$c.labels")
    fi
  done
}
