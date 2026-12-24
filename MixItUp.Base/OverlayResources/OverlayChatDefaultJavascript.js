const messageTemplate = document.querySelector("#message");
const avatarTemplate = document.querySelector("#avatar");
const badgeTemplate = document.querySelector("#badge");
const pronounsTemplate = document.querySelector("#pronouns");
const usernameTemplate = document.querySelector("#username");
const textTemplate = document.querySelector("#text");
const emoteTemplate = document.querySelector("#emote");

const list = document.getElementById("list");

const maxMessages = 100;
var pendingMessage = [];

const messageDelayTime = {MessageDelayTime};
const messageRemovalTime = {MessageRemovalTime};
const addMessagesToTop = {AddMessagesToTop};
const displayAlejoPronouns = {DisplayAlejoPronouns};

function add(data)
{
    let message = messageTemplate.content.cloneNode(true);
    let messageSpan = message.querySelector(".message");
    
    let avatar = avatarTemplate.content.cloneNode(true);
    let avatarImage = avatar.firstElementChild;
    avatarImage.alt = "";
    avatarImage.hidden = true;
    if (typeof data.User.AvatarLink === "string" && data.User.AvatarLink.trim().length > 0)
    {
        avatarImage.addEventListener("load", () => { avatarImage.hidden = false; }, { once: true });
        avatarImage.src = data.User.AvatarLink;
    }
    messageSpan.appendChild(avatar);

    addBadge(messageSpan, data.User.PlatformBadgeFullLink, {ShowPlatformBadge});
    addBadge(messageSpan, data.User.PlatformRoleBadgeLink, {ShowRoleBadge});
    addBadge(messageSpan, data.User.PlatformSubscriberBadgeLink, {ShowSubscriberBadge});
    addBadge(messageSpan, data.User.PlatformSpecialtyBadgeLink, {ShowSpecialtyBadge});
    
    if (displayAlejoPronouns && data.User.AlejoPronoun.length > 0)
    {
        let pronouns = pronounsTemplate.content.cloneNode(true);
        pronouns.firstElementChild.style.color = data.User.Color;
        pronouns.firstElementChild.textContent = `[${data.User.AlejoPronoun}]`;
        messageSpan.appendChild(pronouns);
    }
    
    let username = usernameTemplate.content.cloneNode(true);
    username.firstElementChild.style.color = data.User.Color;
    username.firstElementChild.textContent = data.User.DisplayName + ":";
    messageSpan.appendChild(username);
    
    data.Message.forEach(messagePart =>
    {
        if (messagePart.Type === "Text")
        {
            let text = textTemplate.content.cloneNode(true);
            // Preserve the sender's hard breaks inside this inline span. Template
            // indentation outside the span still collapses to normal word spacing.
            text.firstElementChild.style.whiteSpace = "pre-line";
            text.firstElementChild.textContent = messagePart.Content;
            messageSpan.appendChild(text);
        }
        else if (messagePart.Type === "Emote")
        {
            let emote = emoteTemplate.content.cloneNode(true);
            emote.firstElementChild.src = messagePart.Content;
            messageSpan.appendChild(emote);
        }
    });

    let container = document.createElement("div");
    container.id = data.MessageID;
    container.dataset.platform = data.Platform;
    container.setAttribute('username', data.User.Username);
    container.appendChild(message);
    
    pendingMessage.push(container);
    if (messageDelayTime > 0)
    {
        setTimeout(() => {
            addInternal(container);
        }, messageDelayTime * 1000);
    }
    else
    {
        addInternal(container);
    }
}

function remove(data)
{
    for (let i = 0; i < pendingMessage.length; i++)
    {
        if (pendingMessage[i].id == data.MessageID)
        {
            pendingMessage.splice(i, 1);
            return;
        }
        else if ((data.MessageIDPrefix && pendingMessage[i].id.startsWith(data.MessageIDPrefix)) ||
                 (data.Username && pendingMessage[i].getAttribute("username") == data.Username &&
                  (!data.Platform || pendingMessage[i].dataset.platform === data.Platform)))
        {
            pendingMessage.splice(i, 1);
            i--;
        }
    }
    
    for (let i = 0; i < list.children.length; i++)
    {
        if (list.children[i].id == data.MessageID)
        {
            list.removeChild(list.children[i]);
            return;
        }
        else if ((data.MessageIDPrefix && list.children[i].id.startsWith(data.MessageIDPrefix)) ||
                 (data.Username && list.children[i].getAttribute("username") == data.Username &&
                  (!data.Platform || list.children[i].dataset.platform === data.Platform)))
        {
            list.removeChild(list.children[i]);
            i--;
        }
    }
}

function clear(data)
{
    pendingMessage.length = 0;
    while (list.childElementCount > 0)
    {
        list.removeChild(list.lastElementChild);
    }
}

function addBadge(messageSpan, url, include)
{
    if (include && url != null && url.length > 0)
    {
        let badge = badgeTemplate.content.cloneNode(true);
        badge.firstElementChild.src = url;
        messageSpan.appendChild(badge);
    }
}

function addInternal(message)
{
    const index = pendingMessage.indexOf(message);
    if (index === -1)
    {
        return;
    }
    pendingMessage.splice(index, 1);
    
    if (addMessagesToTop)
    {
        list.insertBefore(message, list.firstChild);
    }
    else
    {
        list.appendChild(message);
    }
    
    performAnimation("{MessageAddedAnimationFramework}", "{MessageAddedAnimationName}", message).then((result) =>
    {
        
    });
    
    if (messageRemovalTime > 0)
    {
        setTimeout(() => {
            removeInternal(message);
        }, messageRemovalTime * 1000);
    }
    
    if (list.childElementCount > maxMessages)
    {
        if (addMessagesToTop)
        {
            list.removeChild(list.lastChild);
        }
        else
        {
            list.removeChild(list.firstChild);
        }
    }
}

function removeInternal(message)
{
    performAnimation("{MessageRemovedAnimationFramework}", "{MessageRemovedAnimationName}", message).then((result) =>
    {
        if (message.parentNode === list) list.removeChild(message);
    });
}
