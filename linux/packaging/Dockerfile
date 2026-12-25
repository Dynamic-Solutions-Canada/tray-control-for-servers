# Builds, tests and previews the Linux app. Debian 12 sets the oldest system the AppImage runs on (glibc 2.36).
FROM debian:12-slim@sha256:8fc23199a66929a35c183c2592c022cd5a99f07fd512fc0e1b9cee4b7329fe2c
ENV DEBIAN_FRONTEND=noninteractive PIP_DISABLE_PIP_VERSION_CHECK=1
RUN apt-get update -qq && apt-get install -y --no-install-recommends \
    python3 python3-pip patchelf squashfs-tools ca-certificates desktop-file-utils file \
    libglib2.0-0 libgtk-3-0 libdbus-1-3 libfontconfig1 libfreetype6 \
    libegl1 libopengl0 libgl1 libglx0 libxkbcommon0 libxkbcommon-x11-0 \
    libwayland-client0 libwayland-cursor0 libwayland-egl1 \
    libxcb-cursor0 libxcb-glx0 libxcb-icccm4 libxcb-image0 libxcb-keysyms1 libxcb-randr0 \
    libxcb-render-util0 libxcb-shape0 libxcb-shm0 libxcb-sync1 libxcb-xfixes0 libxcb-xinerama0 libxcb-xkb1 \
    fonts-noto-core fonts-noto-cjk dbus openssh-client \
    && rm -rf /var/lib/apt/lists/*
COPY requirements.txt requirements-checks.txt /tmp/
RUN python3 -m pip install --break-system-packages --no-cache-dir --target /opt/site --requirement /tmp/requirements.txt \
    && python3 -m pip install --break-system-packages --no-cache-dir --requirement /tmp/requirements-checks.txt
ENV PYTHONPATH=/opt/site PYTHONDONTWRITEBYTECODE=1
WORKDIR /src
