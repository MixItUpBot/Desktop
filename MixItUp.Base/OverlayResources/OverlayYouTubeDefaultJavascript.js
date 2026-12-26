let youtubeVideoPlayer;
let youtubeStarted = false;
let youtubeFinished = false;
let youtubeClosed = false;

// The duration timer also calls removeSelf. Dispose even when OBS keeps the iframe hidden.
const removeYouTubeAction = removeSelf;
removeSelf = function () {
    if (youtubeClosed) { return; }
    youtubeClosed = true;
    try { youtubeVideoPlayer?.destroy(); }
    finally { removeYouTubeAction(); }
};

function onYouTubeIframeAPIReady() {
    if (youtubeClosed || youtubeVideoPlayer) { return; }
    youtubeVideoPlayer = new YT.Player("youtube-player", {
        height: {HeightNumber},
        width: {WidthNumber},
        videoId: '{VideoID}',
        playerVars: { 'controls': 0, 'modestbranding': 1, 'start': {StartTime} },
        events: {
            'onReady': function (event) {
                if (youtubeStarted || youtubeFinished || youtubeClosed) { return; }
                youtubeStarted = true;
                event.target.setVolume({Volume});
                event.target.setLoop(false);
                event.target.frameBorder = 0;
                event.target.playVideo();
            },
            'onStateChange': function (event) {
                if (!youtubeFinished && !youtubeClosed && event.data == YT.PlayerState.ENDED) {
                    youtubeFinished = true;
                    if (duration == 0.0)
                    {
                        performAnimation("{ExitAnimationFramework}", "{ExitAnimationName}", main).then((result) =>
                        {
                            removeSelf();
                        });
                    }
                }
            }
        }
    });
}

var youtubePlayerScript = document.createElement('script');
youtubePlayerScript.src = "https://www.youtube.com/iframe_api";
var firstScriptTag = document.getElementsByTagName('script')[0];
firstScriptTag.parentNode.insertBefore(youtubePlayerScript, firstScriptTag);
