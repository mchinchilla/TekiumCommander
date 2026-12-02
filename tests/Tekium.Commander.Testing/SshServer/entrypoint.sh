#!/bin/sh
# The host key is mounted read-only from the test; sshd wants it private, so it is copied with the right mode.
set -e
cp /keys/host /etc/ssh/ssh_host_ed25519_key
cp /keys/host_rsa /etc/ssh/ssh_host_rsa_key
chmod 600 /etc/ssh/ssh_host_ed25519_key /etc/ssh/ssh_host_rsa_key
if [ -f /keys/authorized_keys ]; then
  mkdir -p /home/tester/.ssh
  cp /keys/authorized_keys /home/tester/.ssh/authorized_keys
  chown -R tester:tester /home/tester/.ssh
  chmod 700 /home/tester/.ssh
  chmod 600 /home/tester/.ssh/authorized_keys
fi
# A container a crashed test run leaves behind stops on its own after an hour.
# Extra arguments are sshd options a test asks for (-o Name=value).
exec timeout 3600 /usr/sbin/sshd -D -e "$@"
