# Create your AWS server for Discord bots (beginner guide)

This guide takes you from zero to a server ready for Disdock, hosted in **North Virginia (us-east-1)**. The same walkthrough is built into Disdock: on first launch, choose **“I create an AWS EC2 instance”**. Allow 15 to 20 minutes the first time. *[Version française](fr/guide-aws-ec2.md)*

> Why North Virginia? It is close to Discord's servers on the US East Coast, so your bots answer quickly, and it is one of the cheapest AWS regions.

## 1. Create your AWS account

1. Go to [Create an AWS account](https://portal.aws.amazon.com/billing/signup): e-mail, account name, password, contact details, bank card, SMS or call check.
2. Support plan: **Basic** (free).
3. Secure the account: [Account security](https://console.aws.amazon.com/iam/home#/security_credentials) → **Assign MFA device** with an authenticator app.

New accounts usually get welcome credits: check the current conditions on the [AWS Free Tier](https://aws.amazon.com/free/) page.

> Never give your AWS password or an “access key” to a tool. Disdock does not need them: it only uses SSH.

## 2. Set a budget alert

[Create a budget](https://console.aws.amazon.com/costmanagement/home#/budgets/create) → **Use a template (simplified)** → **Monthly cost budget** → amount (for example $10) and your e-mail → **Create budget**.

## 3. Choose the region

Open the [EC2 console in North Virginia](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#Home:). At the top right, the region must be **US East (N. Virginia)**. Stay in this region for everything that follows.

## 4. Launch an Ubuntu instance

[Launch an instance](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#LaunchInstances:):

- **Name and tags**: `disdock`
- **Application and OS images**: **Ubuntu** → **Ubuntu Server 24.04 LTS**, **64-bit (x86)**

Do not launch yet: the next settings are further down the same page.

## 5. Choose the size

| Instance type | Memory | For |
|---|---|---|
| **t3.small** (recommended) | 2 GiB | several bots, every Disdock template |
| t3.micro | 1 GiB | one or two small Node.js or Python bots (not the Rust template) |

The price shows next to each type; see [EC2 pricing](https://aws.amazon.com/ec2/pricing/on-demand/). You can change it later (stopped instance → **Actions → Instance settings → Change instance type**).

## 6. Create the login key (.pem)

**Key pair (login)** → **Create new key pair**: name `disdock`, type **ED25519**, format **.pem**. Your browser downloads `disdock.pem` into **Downloads**; do not rename it, Disdock finds it by itself.

> AWS gives you this key only once. Anyone who has it can get into your server: never share it, never commit it.

## 7. Close the server to everyone but you

**Network settings**: keep **Create security group**, tick **Allow SSH traffic from** → **My IP** (not *Anywhere*), leave HTTP and HTTPS unticked.

## 8. Disk, then launch

**Configure storage**: **20 GiB**, **gp3**. Then **Launch instance**, open it (`i-…`) and wait about 2 minutes for **Running** and **2/2 checks passed**.

## 9. Give the server a fixed address

[Elastic IP addresses](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#Addresses:) → **Allocate Elastic IP address** → **Allocate**, then select it → **Actions → Associate Elastic IP address** → instance `disdock` → **Associate**.

> AWS bills every public IPv4 address a few dollars a month, fixed or not. An Elastic IP kept without an instance is still billed: release it if you delete the server.

## 10. Copy the address (and the fingerprint)

In [Instances](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#Instances:), open `disdock` and copy the **Public IPv4 address**. Optional but recommended: **Actions → Monitor and troubleshoot → Get system log**, find `BEGIN SSH HOST KEY FINGERPRINTS` and note the **ED25519** line.

## The connection, automatically

In Disdock's **SSH connection** step, paste the address and click **Test the connection**. Disdock:

1. finds `disdock.pem` in Downloads (or use **Find my key**), copies it to `%USERPROFILE%\.ssh\disdock\` and makes it readable by your Windows account only, as SSH requires;
2. waits up to 3 minutes for the instance to finish booting, retrying every 10 seconds;
3. shows the server fingerprint: accept it if it matches the one from step 10;
4. checks the server (systemd, sudo, curl) and moves on to the **agent install** by itself.

Tick your bots' languages and click **Install the agent**: Disdock sets everything up over SSH and saves its access, then connects automatically every time it opens.

## If it gets stuck

| Message | What to do |
|---|---|
| *The server does not answer yet…* then *Your current public IP address is …* | Your home IP changed, or the instance is stopped. [Security groups](https://us-east-1.console.aws.amazon.com/ec2/home?region=us-east-1#SecurityGroups:) → the instance group → **Edit inbound rules** → SSH rule, source **My IP** → **Save**. |
| *The server refuses the key* | Wrong user (`ubuntu` on Ubuntu) or a key from another instance. |
| *The server identity changed* | You recreated the instance at the same address: remove its old line from `%USERPROFILE%\.ssh\known_hosts`. Otherwise, stop there. |

More: [troubleshooting](troubleshooting.md).

## Stop paying

- **Stopping** the instance stops the server cost, but its disk and IP address are still billed.
- To **delete everything**: Actions → Instance state → **Terminate** (its disk goes with it), then Elastic IP addresses → **Release**. You can also delete the `disdock` key pair and the budget.
