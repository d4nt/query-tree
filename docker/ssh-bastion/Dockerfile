# Throwaway SSH bastion for testing QueryTree's SSH tunnelling. NEVER use in production.
FROM alpine:3.20
RUN apk add --no-cache openssh-server \
 && ssh-keygen -A \
 && adduser -D -s /bin/sh tunnelpw \
 && echo 'tunnelpw:tunnelpw' | chpasswd \
 && adduser -D -s /bin/sh tunnelkey \
 && echo "tunnelkey:$(head -c 24 /dev/urandom | base64)" | chpasswd \
 && mkdir -p /home/tunnelkey/.ssh \
 && chown -R tunnelkey:tunnelkey /home/tunnelkey/.ssh && chmod 700 /home/tunnelkey/.ssh
COPY sshd_config /etc/ssh/sshd_config.d/bastion.conf
COPY entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh && echo 'Include /etc/ssh/sshd_config.d/*.conf' | cat - /etc/ssh/sshd_config > /etc/ssh/sshd_config.new && mv /etc/ssh/sshd_config.new /etc/ssh/sshd_config
EXPOSE 22
ENTRYPOINT ["/entrypoint.sh"]
