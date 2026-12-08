#!/bin/sh
# Generates a THROWAWAY keypair for the compose ssh-bastion's key user. Never use in production.
# Output (git-ignored): docker/ssh-bastion/keys/bastion_test_key{,.pub}. Safe to re-run (keeps existing).
set -e
dir="$(cd "$(dirname "$0")" && pwd)/keys"
mkdir -p "$dir"
[ -f "$dir/bastion_test_key" ] || ssh-keygen -q -t ed25519 -N '' -C 'querytree-test-bastion' -f "$dir/bastion_test_key"
echo "$dir/bastion_test_key"
