#!/bin/zsh -f
# Start the local OpenAI service for this session. Never store the key in the project.
set -eu
cd -- "${0:A:h}"
if [[ ${1:-} == --bridge ]]; then
    # Run the Editor selection separately. The bridge never receives an API key.
    env -u OPENAI_API_KEY python3 -B -m backend.stage5.unity_bridge
fi
print 'CLSR live AI · OpenAI requests during scored AI rounds are billable.'
if [[ -z ${OPENAI_API_KEY:-} ]]; then
    if [[ ! -t 0 ]]; then
        print -u2 'Open this launcher in Terminal to enter the key privately.'
        exit 1
    fi
    read -rs 'OPENAI_API_KEY?OpenAI API key (hidden, for this session only): '
    print
    [[ -n $OPENAI_API_KEY ]] || { print -u2 'No key entered. AI service did not start.'; exit 1; }
    export OPENAI_API_KEY
fi
print 'Keep this window open during the game. Press Control-C to stop.'
export CLSR_ALLOW_LIVE=1
exec python3 -B -m backend.stage5.server --provider openai
