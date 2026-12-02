# OpenSSH test server for the SFTP plugin's tests (docs/adr/0023). Native arm64 and amd64, no emulation.
FROM alpine:3.20
RUN apk add --no-cache openssh-server openssh-sftp-server \
 && adduser -D -s /bin/sh tester \
 && echo 'tester:secret' | chpasswd \
 && mkdir -p /run/sshd
COPY sshd_config /etc/ssh/sshd_config
COPY entrypoint.sh /entrypoint.sh
RUN chmod 755 /entrypoint.sh
EXPOSE 22
ENTRYPOINT ["/entrypoint.sh"]
