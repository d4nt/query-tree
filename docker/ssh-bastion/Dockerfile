# Throwaway SSH bastion for testing QueryTree's SSH tunnelling. NEVER use in production.
FROM alpine:3.23
RUN apk add --no-cache openssh-server \
 && ssh-keygen -A \
 && adduser -D -s /sbin/nologin tunnelpw \
 && echo 'tunnelpw:tunnelpw' | chpasswd \
 && adduser -D -s /sbin/nologin tunnelkey \
 && echo "tunnelkey:$(head -c 24 /dev/urandom | base64)" | chpasswd \
 && mkdir -p /home/tunnelkey/.ssh \
 && chown -R tunnelkey:tunnelkey /home/tunnelkey/.ssh && chmod 700 /home/tunnelkey/.ssh
COPY sshd_config /etc/ssh/sshd_config.d/bastion.conf
COPY entrypoint.sh /entrypoint.sh
# Alpine's sshd_config includes sshd_config.d/ first, so bastion.conf wins over its defaults
# (which turn TCP forwarding off).
RUN chmod +x /entrypoint.sh
EXPOSE 22
ENTRYPOINT ["/entrypoint.sh"]
