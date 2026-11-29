#!/bin/bash
# usage: q.sh <name> <cmdline>...   writes queue/<name>.cmd, waits for .res, prints it
cd /d/work/epprj/_gen/off
n=$1; shift
rm -f queue/$n.res queue/$n.done
printf '%s\n' "$@" > queue/$n.tmp && mv queue/$n.tmp queue/$n.cmd
for i in $(seq 1 2400); do [ -f queue/$n.res ] && break; tasklist | grep -q offhost || { echo "HOST DIED"; tail -5 host.log; exit 1; }; sleep 0.1; done
cat queue/$n.res
