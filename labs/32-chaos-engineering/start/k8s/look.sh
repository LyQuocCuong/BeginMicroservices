# Runs on the node. Chaos Mesh breaks the network inside of a pod, so the counters of the kernel are there too.
seen=""
for process in $(pgrep -f "dotnet app.dll|redis-server|postgres"); do
  pod=$(nsenter -t $process -u hostname 2>/dev/null)
  [ -z "$pod" ] || [ "$pod" = "$(hostname)" ] && continue
  case "$seen" in *" $pod "*) continue;; esac; seen="$seen $pod "
  nsenter -t $process -n tc -s qdisc show dev eth0 2>/dev/null | awk -v pod="$pod" '
    /netem/ { rule = ""; for (i = 1; i <= NF; i++) { if ($i == "seed") break; if (found && i > found + 1) rule = rule $i " "; if ($i == "limit") found = i }
              getline; gsub(/[(,]/, ""); print pod ": " rule "- packets that met the rule: " $4 + $7 ", lost: " $7; found = 0 }'
  nsenter -t $process -n iptables-legacy -nvxL 2>/dev/null | awk -v pod="$pod" '/DROP/ && /match-set/ { lost += $1; n++ } END { if (n) print pod ": partition - packets lost: " lost }'
done | sort -u
