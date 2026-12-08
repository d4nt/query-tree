#!/bin/sh
# Installs the public key from /keys/bastion_test_key.pub (made by gen-keys.sh) for tunnelkey.
set -e
if [ -f /keys/bastion_test_key.pub ]; then
  cp /keys/bastion_test_key.pub /home/tunnelkey/.ssh/authorized_keys
  chown tunnelkey:tunnelkey /home/tunnelkey/.ssh/authorized_keys
  chmod 600 /home/tunnelkey/.ssh/authorized_keys
else
  echo "ssh-bastion: no /keys/bastion_test_key.pub; key login disabled (run docker/ssh-bastion/gen-keys.sh)" >&2
fi
exec /usr/sbin/sshd -D -e
